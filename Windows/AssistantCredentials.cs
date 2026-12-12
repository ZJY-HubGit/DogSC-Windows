using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace DogSC
{
    internal static class AssistantCredentials
    {
        static readonly Dictionary<string,string> session=new Dictionary<string,string>(StringComparer.Ordinal);

        static string Scope(string address)
        {
            try{return AssistantApi.Endpoint(address).AbsoluteUri;}
            catch(ArgumentException){return "";}
        }

        internal static bool Remembered(string address)
        {
            return PortPreferences.ProtectedKey.Length>0 && Scope(address)==PortPreferences.KeyEndpoint;
        }

        internal static string Read(string address)
        {
            string scope=Scope(address), value;
            if(scope.Length==0)return "";
            if(session.TryGetValue(scope,out value))return value;
            if(Remembered(address)){
                try{return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(PortPreferences.ProtectedKey),
                    Encoding.UTF8.GetBytes(scope),DataProtectionScope.CurrentUser));}
                catch(CryptographicException){return "";}
                catch(FormatException){return "";}
            }
            string configured=Environment.GetEnvironmentVariable("OPENAI_BASE_URL")??"https://api.openai.com/v1";
            return scope==Scope(configured)?Environment.GetEnvironmentVariable("OPENAI_API_KEY")??"":"";
        }

        internal static void Set(string address,string value,bool remember)
        {
            // Validate the destination before associating a secret with it.
            string scope=AssistantApi.Endpoint(address).AbsoluteUri;
            session[scope]=value;
            if(remember && value.Length>0){
                var encrypted=ProtectedData.Protect(Encoding.UTF8.GetBytes(value),Encoding.UTF8.GetBytes(scope),DataProtectionScope.CurrentUser);
                PortPreferences.KeyEndpoint=scope;
                PortPreferences.ProtectedKey=Convert.ToBase64String(encrypted);
            }else if(scope==PortPreferences.KeyEndpoint){
                PortPreferences.KeyEndpoint=PortPreferences.ProtectedKey="";
            }
        }
    }
}
