using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace DogSC
{
    // Shared-mode WASAPI supports the endpoint's native mix format, including Bluetooth devices.
    internal sealed class CaptureAudio : IDisposable
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator {}
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        interface IDevices {
            void EnumAudioEndpoints(int flow, uint mask, out ICollection devices);
            void GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
            void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
        }
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
        interface ICollection { void GetCount(out uint count); void Item(uint index, out IDevice device); }
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        interface IDevice {
            void Activate(ref Guid iid, uint context, IntPtr activation, [MarshalAs(UnmanagedType.IUnknown)] out object result);
            void OpenPropertyStore(uint mode, out IStore store);
            void GetId([MarshalAs(UnmanagedType.LPWStr)] out string value);
        }
        [StructLayout(LayoutKind.Sequential)] struct Key { public Guid Format; public uint Id; }
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
        interface IStore {
            void GetCount(out uint count);
            void GetAt(uint index, out Key key);
            void GetValue(ref Key key, IntPtr variant);
        }
        [DllImport("ole32.dll")] static extern int PropVariantClear(IntPtr variant);
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2")]
        interface IClient {
            void Initialize(int share, uint flags, long buffer, long period, IntPtr format, IntPtr session);
            void GetBufferSize(out uint frames);
            void GetStreamLatency(out long value);
            void GetCurrentPadding(out uint frames);
            void IsFormatSupported(int share, IntPtr format, out IntPtr closest);
            void GetMixFormat(out IntPtr format);
            void GetDevicePeriod(out long def, out long min);
            void Start();
            void Stop();
            void Reset();
            void SetEventHandle(IntPtr handle);
            void GetService(ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)] out object result);
        }
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317")]
        interface ICapture {
            void GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpc100ns);
            void ReleaseBuffer(uint count);
            void GetNextPacketSize(out uint frames);
        }
        internal sealed class Endpoint {
            internal string Id, Name;
            public override string ToString() { return Name; }
        }
        internal static List<Endpoint> Microphones() {
            var values = new List<Endpoint>();
            var enumerator = (IDevices)new Enumerator();
            ICollection items = null;
            try {
                enumerator.EnumAudioEndpoints(1, 1, out items);
                uint count; items.GetCount(out count);
                for (uint i=0; i<count; i++) {
                    IDevice device = null; IStore store = null;
                    IntPtr variant = Marshal.AllocCoTaskMem(32);
                    for(int j=0;j<32;j++) Marshal.WriteByte(variant,j,0);
                    try {
                        items.Item(i,out device);
                        string id; device.GetId(out id);
                        device.OpenPropertyStore(0,out store);
                        Key key = new Key { Format = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Id = 14 };
                        store.GetValue(ref key, variant);
                        string name = Marshal.ReadInt16(variant)==31 ? Marshal.PtrToStringUni(Marshal.ReadIntPtr(variant,8)) : null;
                        values.Add(new Endpoint { Id=id, Name=name ?? "麦克风" });
                    } finally { PropVariantClear(variant); Marshal.FreeCoTaskMem(variant); Release(store); Release(device); }
                }
            } finally { Release(items); Release(enumerator); }
            return values;
        }
        [ComImport,InterfaceType(ComInterfaceType.InterfaceIsIUnknown),Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064")]
        interface IMeter {void GetPeakValue(out float peak);}
        internal sealed class Meter : IDisposable {
            IDevices devices;IDevice device;IMeter meter;
            internal Meter(string id){
                try{devices=(IDevices)new Enumerator();
                    if(id==null)devices.GetDefaultAudioEndpoint(1,0,out device);else devices.GetDevice(id,out device);
                    var guid=typeof(IMeter).GUID;object o;device.Activate(ref guid,23,IntPtr.Zero,out o);meter=(IMeter)o;
                }catch(COMException){Dispose();}catch(InvalidCastException){Dispose();}
            }
            internal float Read(){if(meter==null)return 0;try{float value;meter.GetPeakValue(out value);return Math.Max(0,Math.Min(1,value));}catch(COMException){return 0;}}
            public void Dispose(){Release(meter);Release(device);Release(devices);meter=null;device=null;devices=null;}
        }
        static void Release(object value) { if(value!=null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value); }
        internal string Format, Path;
        internal int Rate, Channels;
        internal double StartUtc;
        internal Exception Error;
        readonly string id;
        readonly bool loopback;
        volatile bool ending;
        readonly ManualResetEvent ready = new ManualResetEvent(false);
        Thread worker;
        internal CaptureAudio(string path, string endpoint, bool system) { Path=path; id=endpoint; loopback=system; }
        internal void Start() {
            worker=new Thread(Run); worker.IsBackground=true; worker.SetApartmentState(ApartmentState.MTA); worker.Start();
            if (!ready.WaitOne(8000)) { ending=true; throw new IOException("音频设备启动超时"); }
            if(Error!=null) throw new IOException("无法启动音频设备：" + Error.Message,Error);
        }
        internal static double UtcNow() { return (DateTime.UtcNow.Ticks-621355968000000000L)/10000000.0; }
        static void Silence(Stream stream, byte[] zero, long bytes) {
            while(bytes>0) { int n=(int)Math.Min(bytes,zero.Length); stream.Write(zero,0,n); bytes-=n; }
        }
        void Run() {
            IDevices devices=null; IDevice device=null; IClient client=null; ICapture capture=null;
            IntPtr format=IntPtr.Zero; bool started=false;
            try {
                devices=(IDevices)new Enumerator();
                if(id==null) devices.GetDefaultAudioEndpoint(loopback?0:1,0,out device); else devices.GetDevice(id,out device);
                Guid iid=typeof(IClient).GUID; object value;
                device.Activate(ref iid,23,IntPtr.Zero,out value); client=(IClient)value;
                client.GetMixFormat(out format);
                int tag=(ushort)Marshal.ReadInt16(format,0), bits=Marshal.ReadInt16(format,14);
                Channels=Marshal.ReadInt16(format,2); Rate=Marshal.ReadInt32(format,4);
                int align=Marshal.ReadInt16(format,12);
                if(tag==65534 && Marshal.ReadInt16(format,16)>=22) tag=Marshal.ReadInt32(format,24);
                if(tag==3 && bits==32) Format="f32le";
                else if(tag==1 && (bits==16 || bits==24 || bits==32)) Format="s"+bits+"le";
                else throw new NotSupportedException("不支持此设备的采样格式：" + tag + "/" + bits);
                client.Initialize(0,loopback?0x20000u:0u,1000000,0,format,IntPtr.Zero);
                iid=typeof(ICapture).GUID; client.GetService(ref iid,out value); capture=(ICapture)value;
                using(FileStream output=new FileStream(Path,FileMode.CreateNew,FileAccess.Write,FileShare.Read,65536)) {
                    byte[] buffer=new byte[65536], zero=new byte[65536];
                    long framesWritten=0;
                    client.Start(); started=true;
                    double qpcStart=Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency; StartUtc=UtcNow();
                    ready.Set();
                    do {
                        uint n; capture.GetNextPacketSize(out n);
                        while(n>0) {
                            uint flags; IntPtr ptr; ulong dev,qpc;
                            capture.GetBuffer(out ptr,out n,out flags,out dev,out qpc);
                            try {
                                double sinceStart=(flags&4)==0 && qpc!=0 ? qpc/10000000.0-qpcStart : Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency-qpcStart-(double)n/Rate;
                                long wanted=(long)Math.Round(sinceStart*Rate);
                                // Keep positions for silent loopback intervals, avoiding jitter-induced gaps within a stream.
                                if(wanted>framesWritten+Rate/50) { Silence(output,zero,(wanted-framesWritten)*align); framesWritten=wanted; }
                                int count=checked((int)n*align);
                                if((flags&2)!=0) Silence(output,zero,count);
                                else {
                                    if(buffer.Length<count) buffer=new byte[count];
                                    Marshal.Copy(ptr,buffer,0,count); output.Write(buffer,0,count);
                                }
                                framesWritten+=n;
                            } finally { capture.ReleaseBuffer(n); }
                            capture.GetNextPacketSize(out n);
                        }
                        // WASAPI loopback may send no packets at all while the system is
                        // quiet. Advance the PCM clock conservatively so a live mix with
                        // microphone input can continue during long silent intervals.
                        if(loopback && !ending){
                            long safeFrame=(long)((Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency-qpcStart-1.0)*Rate);
                            if(safeFrame>framesWritten+Rate/4){
                                Silence(output,zero,(safeFrame-framesWritten)*align);framesWritten=safeFrame;
                            }
                        }
                        if(!ending) Thread.Sleep(5);
                    } while(!ending);
                    long desired=(long)Math.Round((Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency-qpcStart)*Rate);
                    Silence(output,zero,(desired-framesWritten)*align);
                }
            } catch(Exception ex) { Error=ex; } finally {
                ready.Set();
                if(started) try { client.Stop(); } catch(COMException) {}
                if(format!=IntPtr.Zero) Marshal.FreeCoTaskMem(format);
                Release(capture); Release(client); Release(device); Release(devices);
            }
        }
        internal void Stop() { ending=true; if(worker!=null && !worker.Join(6000)) throw new IOException("音频设备未响应"); }
        public void Dispose() { ending=true; if(worker==null || worker.Join(6000))ready.Dispose(); }
    }
}



