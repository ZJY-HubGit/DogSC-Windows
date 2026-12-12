// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DogSC
{
    internal static class AppleNative
    {
        const string Library="iPhoneMirror.Core.dll";
        const CallingConvention Call=CallingConvention.Cdecl;
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] internal struct Device
        {
            public uint Size,Version,Id,Port;public int State, Usb,Paired,Accessible;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Udid;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string Product;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string OS;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Connection;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=192)] public string Status;
        }
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] internal struct Status
        {
            public uint Size,Version; public int State;public uint Width,Height;public double Fps,Latency;
            public ulong VideoFrames,AudioPackets;public uint Rate,Channels;public int Failure,Stage,Error;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=192)]public string Message;
        }
        [StructLayout(LayoutKind.Sequential)]internal struct Frame {public uint Size,Version,Width,Height,Stride,Format;public long Time;}
        [StructLayout(LayoutKind.Sequential)]internal struct Packet {public uint Size,Version;public ulong Sequence;public uint Rate;public ushort Channels,Bits;}
        [StructLayout(LayoutKind.Sequential)]internal struct Options
        {
            public uint Size,Version,Width,Height,Fps;public int PlayAudio;public float Volume;
            public uint UsbWidth,UsbHeight,Projection,Decoder,Color;
        }
        [DllImport(Library,CallingConvention=Call)]internal static extern int im_initialize();
        [DllImport(Library,CallingConvention=Call)]internal static extern uint im_api_version();
        [DllImport(Library,CallingConvention=Call)]internal static extern void im_shutdown();
        [DllImport(Library,CallingConvention=Call)]static extern IntPtr im_last_error();
        [DllImport(Library,CallingConvention=Call)]static extern int im_refresh_devices_ex([In,Out] Device[] devices,ref uint count,int refreshMetadata);
        [DllImport(Library,CallingConvention=Call,CharSet=CharSet.Unicode,ExactSpelling=true)]internal static extern int im_session_create(string udid,ref Options options,out ulong session);
        [DllImport(Library,CallingConvention=Call)]internal static extern int im_session_stop(ulong session);
        [DllImport(Library,CallingConvention=Call)]internal static extern void im_session_destroy(ulong session);
        [DllImport(Library,CallingConvention=Call)]static extern int im_session_get_status(ulong session,ref Status status);
        [DllImport(Library,CallingConvention=Call)]internal static extern int im_session_get_latest_video_timestamp(ulong session,out long timestamp);
        [DllImport(Library,CallingConvention=Call)]internal static extern int im_session_copy_latest_video_frame_nv12(ulong session, ref Frame info, [Out]byte[] pixels,ref uint bytes,uint width,uint height);
        [DllImport(Library,CallingConvention=Call)]internal static extern int im_session_copy_next_audio_packet(ulong session,ulong after,ref Packet packet,[Out]byte[] data,ref uint bytes);
        internal static uint Size<T>(){return (uint)Marshal.SizeOf(typeof(T));}
        internal static string Error(int code)
        {
            string msg=Marshal.PtrToStringUni(im_last_error());
            return (String.IsNullOrWhiteSpace(msg)?"设备通信失败":msg)+" ("+code+")";
        }
        internal static void Check(int code){if(code!=0)throw new InvalidOperationException(Error(code));}
        internal static Device[] Devices()
        {
            for(int i=0;i<3;i++)
            {
                uint count=0;Check(im_refresh_devices_ex(null,ref count,0));if(count==0)return new Device[0];
                if(count>256)throw new InvalidOperationException("设备列表过大。");
                var devices=new Device[count];
                for(int j=0;j<devices.Length;j++) devices[j]=new Device {Size=Size<Device>(),Udid="",Name="",Product="",OS="",Connection="",Status=""};
                int ret=im_refresh_devices_ex(devices,ref count,0);if(ret==-3)continue;Check(ret);
                Array.Resize(ref devices,(int)Math.Min(count,(uint)devices.Length));return devices;
            }
            throw new InvalidOperationException("USB 设备列表正在变化，请刷新。");
        }
        internal static Status GetStatus(ulong session)
        {
            var status=new Status{Size=Size<Status>(),Message=""};Check(im_session_get_status(session,ref status));return status;
        }
    }
}

