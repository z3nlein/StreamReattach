// StreamReattach-Installer. SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

enum PresentMethod { Native = 0, Dxgi = 1, Auto = 2 }

class NvidiaException : Exception {
    public readonly int Status;
    public NvidiaException(string call, int status) : base("NvAPI_" + call + ": " + status) { Status = status; }
}

// Reads and changes "Vulkan/OpenGL present method" from the NVIDIA Control Panel for one program.
// Ids and struct layouts are from https://github.com/NVIDIA/nvapi
static class Nvidia {
    const uint PresentMethodId = 0x20D690F8;
    const int SettingNotFound = -160, ExecutableNotFound = -166;
    const int StringSize = 4096, SettingSize = 12320, ApplicationSize = 12296, ProfileSize = 4116;
    const int SettingIdOffset = 4100, SettingValueOffset = 8220;

    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
    static extern IntPtr QueryInterface(uint id);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NoArgs();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int OutHandle(out IntPtr handle);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int OnSession(IntPtr session);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FindApplication(IntPtr session, byte[] name, out IntPtr profile, byte[] application);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int CreateProfile(IntPtr session, byte[] info, out IntPtr profile);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int OnProfile(IntPtr session, IntPtr profile, byte[] data);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int GetSetting(IntPtr session, IntPtr profile, uint id, byte[] setting);

    static T Get<T>(uint id) where T : class {
        IntPtr function = QueryInterface(id);
        if (function == IntPtr.Zero) throw new NvidiaException("QueryInterface", (int)id);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(function, typeof(T));
    }

    static void Check(string call, int status) {
        if (status != 0) throw new NvidiaException(call, status);
    }

    static byte[] Struct(int size) {
        byte[] data = new byte[size];
        Write(data, 0, (uint)size | 1 << 16);
        return data;
    }

    static void Write(byte[] data, int offset, uint value) { BitConverter.GetBytes(value).CopyTo(data, offset); }
    static void Write(byte[] data, int offset, string value) {
        if (value.Length * 2 >= StringSize) throw new PathTooLongException();
        Encoding.Unicode.GetBytes(value).CopyTo(data, offset);
    }

    static T WithSession<T>(Func<IntPtr, T> action) {
        IntPtr session;
        Check("DRS_CreateSession", Get<OutHandle>(0x0694d52e)(out session));
        try {
            Check("DRS_LoadSettings", Get<OnSession>(0x375dbd6b)(session));
            return action(session);
        } finally {
            Get<OnSession>(0xdad9cff8)(session);
        }
    }

    // The NVIDIA driver stores paths with forward slashes
    static string Normalize(string exe) { return Path.GetFullPath(exe).Replace('\\', '/').ToLowerInvariant(); }

    static IntPtr FindProfile(IntPtr session, string exe) {
        byte[] name = new byte[StringSize];
        Write(name, 0, Normalize(exe));
        IntPtr profile;
        int status = Get<FindApplication>(0xeee566b2)(session, name, out profile, Struct(ApplicationSize));
        if (status == ExecutableNotFound) return IntPtr.Zero;
        Check("DRS_FindApplicationByName", status);
        return profile;
    }

    public static bool IsAvailable() {
        try {
            return Get<NoArgs>(0x0150e828)() == 0;
        } catch (Exception) {
            // No NVIDIA driver on this PC
            return false;
        }
    }

    public static PresentMethod Read(string exe) {
        return WithSession(session => {
            IntPtr profile = FindProfile(session, exe);
            if (profile == IntPtr.Zero) return PresentMethod.Auto;
            byte[] setting = Struct(SettingSize);
            int status = Get<GetSetting>(0x73bf8338)(session, profile, PresentMethodId, setting);
            if (status == SettingNotFound) return PresentMethod.Auto;
            Check("DRS_GetSetting", status);
            return (PresentMethod)BitConverter.ToUInt32(setting, SettingValueOffset);
        });
    }

    public static void Save(string exe, PresentMethod method) {
        WithSession(session => {
            IntPtr profile = FindProfile(session, exe);
            if (profile == IntPtr.Zero) {
                byte[] info = Struct(ProfileSize);
                // Same name the NVIDIA Control Panel would use
                Write(info, 4, Path.GetFullPath(exe).ToLowerInvariant());
                Check("DRS_CreateProfile", Get<CreateProfile>(0xcc176068)(session, info, out profile));
                byte[] application = Struct(ApplicationSize);
                Write(application, 8, Normalize(exe));
                Check("DRS_CreateApplication", Get<OnProfile>(0x4347a9de)(session, profile, application));
            }
            byte[] setting = Struct(SettingSize);
            Write(setting, SettingIdOffset, PresentMethodId);
            Write(setting, SettingValueOffset, (uint)method);
            Check("DRS_SetSetting", Get<OnProfile>(0x577dd202)(session, profile, setting));
            Check("DRS_SaveSettings", Get<OnSession>(0xfcbc7e14)(session));
            return true;
        });
    }
}
