using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Authentication;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace DogSC
{
    internal static class AssistantApi
    {
        internal static Uri Endpoint(string address,bool models=false)
        {
            Uri source;
            if(!Uri.TryCreate((address??"").Trim(),UriKind.Absolute,out source) ||
                (source.Scheme!=Uri.UriSchemeHttps && source.Scheme!=Uri.UriSchemeHttp) || String.IsNullOrEmpty(source.Host))
                throw new ArgumentException("请输入完整的 API 地址，例如 https://api.openai.com/v1。");
            if(source.Scheme==Uri.UriSchemeHttp && !source.IsLoopback)
                throw new ArgumentException("远程 API 地址须使用 HTTPS。本机服务可以使用 http://localhost。");
            if(source.UserInfo.Length>0 || source.Fragment.Length>0)
                throw new ArgumentException("API 地址中不能包含登录信息或 # 片段。密钥应填入 API 密钥框。");
            var result=new UriBuilder(source);
            string path=source.AbsolutePath.TrimEnd('/');
            if(path.Length==0)path="/v1";
            if(path.EndsWith("/responses",StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("这里使用 Chat Completions 接口。请填写服务的 /v1 基础地址或 /chat/completions 完整地址。");
            string[] operations={"/chat/completions","/models"};
            string existing=operations.FirstOrDefault(s=>path.EndsWith(s,StringComparison.OrdinalIgnoreCase));
            string action=models?"/models":"/chat/completions";
            if(existing!=action){if(existing!=null)path=path.Substring(0,path.Length-existing.Length);path+=action;}
            result.Path=path;return result.Uri;
        }
        static string SafeDetail(string detail,string secret)
        {
            if(String.IsNullOrWhiteSpace(detail))return "";
            if(!String.IsNullOrEmpty(secret))detail=detail.Replace(secret,"••••");
            detail=Regex.Replace(detail,@"(?i)\b(?:sk-[a-z0-9_.*-]+|Bearer\s+[^\s,;]+)","••••");
            detail=Regex.Replace(detail,@"\s+"," ").Trim();
            return detail.Length>450?detail.Substring(0,450)+"…":detail;
        }
        static string ErrorDetail(Map data,string secret)
        {
            object error=data.Get("error");var info=error as Map;
            string message=info==null?error as string:info.Str("message");
            if(String.IsNullOrWhiteSpace(message))message=data.Str("message");
            return SafeDetail(message,secret);
        }
        static Map Parse(string text)
        {
            if(String.IsNullOrWhiteSpace(text))return null;
            try{return Json.Codec.DeserializeObject(text.TrimStart('\uFEFF')) as Map;}
            catch(ArgumentException){return null;}catch(InvalidOperationException){return null;}
        }
        static string ReadContent(Map message)
        {
            object value=message.Get("content");string text=value as string;if(text!=null)return text;
            // Some compatible servers represent structured output as an object or a sequence of text parts.
            var structured=value as Map;if(structured!=null && structured.ContainsKey("actions"))return Json.Codec.Serialize(structured);
            var parts=value as object[];if(parts==null)return "";
            var body=new StringBuilder();
            foreach(var part in parts.OfType<Map>()){
                string kind=part.Str("type");if(kind!="text"&&kind!="output_text"&&kind!="")continue;
                var content=part.Get("text") as string;if(content!=null)body.Append(content);
            }
            return body.ToString();
        }
        static string Hint(int status)
        {
            if(status==401||status==403)return "请检查密钥及所选模型的访问权限。";
            if(status==404||status==405)return "请核对 API 地址、Chat Completions 路由和模型 ID。";
            if(status==429)return "请检查服务配额或稍后重试。";
            if(status>=300&&status<400)return "请直接填写服务提供方的最终 API 地址。";
            return "";
        }
        static async Task<Map> Send(Uri uri,string secret,object payload,CancellationToken cancellation)
        {
            secret=(secret??"").Trim();bool listing=payload==null;
            if(secret.Any(Char.IsWhiteSpace)||secret.Any(Char.IsControl))throw new ArgumentException("API 密钥包含空格或换行。请只填写密钥本身。");
            var options=new HttpClientHandler{AllowAutoRedirect=false,UseProxy=!uri.IsLoopback,
                AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate,SslProtocols=SslProtocols.None};
            using(options)
            using(var client=new HttpClient(options){Timeout=TimeSpan.FromMinutes(3),MaxResponseContentBufferSize=16*1024*1024})
            using(var request=new HttpRequestMessage(listing?HttpMethod.Get:HttpMethod.Post,uri)){
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                request.Headers.ExpectContinue=false;
                if(secret.Length>0)request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",secret);
                if(!listing)request.Content=new StringContent(Json.Codec.Serialize(payload),Encoding.UTF8,"application/json");
                try{
                    using(var response=await client.SendAsync(request,cancellation).ConfigureAwait(false)){
                        var data=Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));int status=(int)response.StatusCode;
                        string detail=ErrorDetail(data,secret);
                        if(!response.IsSuccessStatusCode){
                            string hint=listing&&(status==404||status==405||status==501)?"服务未提供模型列表。可以手动填写模型 ID 后直接生成方案。":Hint(status);
                            throw new InvalidOperationException("API 返回 HTTP "+status+"。"+(detail==""?"":detail+" ")+hint);
                        }
                        if(data==null)throw new InvalidDataException(listing?"服务没有返回 JSON 模型列表。可以手动填写模型 ID。":"服务返回的内容不是 Chat Completions JSON。请核对 API 地址。");
                        if(data.Get("error")!=null)throw new InvalidOperationException("API 服务返回错误。"+detail);
                        return data;
                    }
                }catch(TaskCanceledException){cancellation.ThrowIfCancellationRequested();throw new TimeoutException("等待 AI 服务超过三分钟，请检查服务状态后重试。");}
                catch(HttpRequestException){throw new IOException("无法连接 AI 服务 "+uri.Host+"。请检查服务地址、网络、代理及 HTTPS 证书。");}
            }
        }
        internal static async Task<string[]> Models(string address,string secret,CancellationToken ct)
        {
            var data=await Send(Endpoint(address,true),secret,null,ct).ConfigureAwait(false);
            var list=(data.Get("data")??data.Get("models")) as object[];
            var models=(list??new object[0]).Select(o=>o is string?(string)o:(o as Map).Str("id",(o as Map).Str("name")))
                .Where(id=>!String.IsNullOrWhiteSpace(id)).Select(id=>id.Trim()).Distinct(StringComparer.Ordinal)
                .OrderBy(id=>id,StringComparer.OrdinalIgnoreCase).ToArray();
            if(models.Length==0)throw new InvalidDataException("该服务没有列出可用模型。可以手动填写服务提供方的模型 ID 后继续。");
            return models;
        }
        internal static async Task<string> Complete(string address,string secret,string model,string prompt,CancellationToken cancellation)
        {
            model=(model??"").Trim();if(model.Length==0)throw new ArgumentException("请填写服务提供方的模型 ID。");
            var payload=new{model=model,messages=new[]{new{role="user",content=prompt}}};
            var data=await Send(Endpoint(address),secret,payload,cancellation).ConfigureAwait(false);
            var choice=data.Rows("choices").FirstOrDefault();var message=choice.Obj("message");
            if(choice.Str("finish_reason")=="length")throw new InvalidDataException("模型输出已达到长度限制。请缩短本次剪辑要求，或改用支持更长输出的模型。");
            string result=ReadContent(message);
            if(!String.IsNullOrWhiteSpace(result))return result;
            string refusal=SafeDetail(message.Str("refusal"),secret);
            throw new InvalidDataException(refusal.Length>0?"模型没有执行此次请求。"+refusal:"API 响应缺少 choices[0].message.content 文本。请核对服务支持的接口和模型。");
        }
    }
}
