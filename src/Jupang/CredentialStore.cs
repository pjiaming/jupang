using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Jupang
{
    internal interface ICredentialStore
    {
        string Read(string target);
        bool Exists(string target);
        void Write(string target, string password);
        void Delete(string target);
    }

    internal sealed class WindowsCredentialStore : ICredentialStore
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct Credential
        {
            public uint Flags, Type;
            public string TargetName, Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public uint CredentialBlobSize;
            public IntPtr CredentialBlob;
            public uint Persist, AttributeCount;
            public IntPtr Attributes;
            public string TargetAlias, UserName;
        }

        [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);
        [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredWrite(ref Credential credential, uint flags);
        [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredDelete(string target, uint type, uint flags);
        [DllImport("advapi32.dll")] private static extern void CredFree(IntPtr credential);

        public string Read(string target)
        {
            IntPtr pointer;
            if (!CredRead(target, 1, 0, out pointer))
            {
                int error = Marshal.GetLastWin32Error();
                if (error == 1168) return null;
                throw new Win32Exception(error, "无法读取 Windows 凭据。");
            }
            try
            {
                var credential = (Credential)Marshal.PtrToStructure(pointer, typeof(Credential));
                return Marshal.PtrToStringUni(credential.CredentialBlob, (int)credential.CredentialBlobSize / 2);
            }
            finally { CredFree(pointer); }
        }

        public bool Exists(string target)
        {
            IntPtr pointer;
            if (CredRead(target, 1, 0, out pointer)) { CredFree(pointer); return true; }
            int error = Marshal.GetLastWin32Error();
            if (error == 1168) return false;
            throw new Win32Exception(error, "无法读取 Windows 凭据。");
        }

        public void Write(string target, string password)
        {
            IntPtr blob = Marshal.StringToCoTaskMemUni(password);
            try
            {
                var credential = new Credential { Type = 1, TargetName = target, UserName = "Jupang", Persist = 2, CredentialBlobSize = (uint)(password.Length * 2), CredentialBlob = blob };
                if (!CredWrite(ref credential, 0)) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法保存 Windows 凭据。");
            }
            finally { Marshal.ZeroFreeCoTaskMemUnicode(blob); }
        }

        public void Delete(string target)
        {
            if (!CredDelete(target, 1, 0) && Marshal.GetLastWin32Error() != 1168)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "无法移除 Windows 凭据。");
        }
    }
}
