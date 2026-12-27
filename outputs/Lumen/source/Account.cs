using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

public static class LumenAccount
{
    [StructLayout(LayoutKind.Sequential)]
    private struct UserInfo10 {
        public IntPtr Name, Comment, UserComment, FullName;
    }

    [DllImport("Netapi32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    private static extern uint NetUserGetInfo(string server, string user, uint level, out IntPtr data);

    [DllImport("Netapi32.dll", ExactSpelling=true)]
    private static extern uint NetApiBufferFree(IntPtr data);

    public static string DisplayName()
    {
        string localName = Environment.UserName;
        IntPtr data = IntPtr.Zero;
        try {
            // The null server argument selects this PC's account database.
            if (NetUserGetInfo(null, localName, 10, out data) == 0 && data != IntPtr.Zero) {
                var entry = (UserInfo10)Marshal.PtrToStructure(data, typeof(UserInfo10));
                string full = Marshal.PtrToStringUni(entry.FullName);
                if (!String.IsNullOrWhiteSpace(full) && !full.Contains("@"))
                    return full.Trim();
            }
        } catch (ExternalException) {
        } catch (System.Security.SecurityException) {
        } finally {
            if (data != IntPtr.Zero) NetApiBufferFree(data);
        }
        return localName;
    }

    public static ImageSource Avatar()
    {
        try {
            string sid;
            using (var me = WindowsIdentity.GetCurrent()) sid = me.User.Value;
            using (var key = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\" + sid, false)) {
                if (key == null) return null;
                foreach (int size in new[] { 96, 192, 208, 240, 448, 424, 1080, 64, 48, 40, 32 }) {
                    string path = key.GetValue("Image" + size) as string;
                    if (String.IsNullOrEmpty(path) || path.Length < 3 ||
                        path[1] != ':' || path[2] != '\\') continue;
                    try {
                        if (new DriveInfo(path.Substring(0, 3)).DriveType != DriveType.Fixed) continue;
                        using (var file = File.Open(path, FileMode.Open, FileAccess.Read,
                                                    FileShare.ReadWrite | FileShare.Delete)) {
                            var image = new BitmapImage();
                            image.BeginInit();
                            image.CacheOption = BitmapCacheOption.OnLoad;
                            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                            image.DecodePixelWidth = Math.Min(96, size);
                            image.StreamSource = file;
                            image.EndInit();
                            image.Freeze();
                            return image;
                        }
                    } catch (IOException) {
                    } catch (UnauthorizedAccessException) {
                    } catch (ArgumentException) {
                    } catch (NotSupportedException) {
                    } catch (FormatException) {
                    } catch (ExternalException) {
                    }
                }
            }
        } catch (System.Security.SecurityException) {
        } catch (UnauthorizedAccessException) {
        } catch (IOException) {
        }
        return null;
    }
}
