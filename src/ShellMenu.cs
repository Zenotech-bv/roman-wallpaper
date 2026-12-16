// Roman Wallpaper - registers the Windows 11 desktop menu entry ("Next Roman wallpaper").
// The entry lives in a small signed sparse package (RomanWallpaperShell.msix) that points at the install folder.
// Windows only installs packages whose signing certificate it trusts, so the first registration adds the
// app's own certificate to Local Machine > Trusted People (one UAC prompt).
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32;

namespace RomanWallpaper
{
    public static class ShellMenu
    {
        public const string PackageName = "RomanWallpaper.ShellMenu";
        const string ClassicKey = @"Software\Classes\DesktopBackground\Shell\RomanWallpaperNext";

        static string Dir { get { return Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location); } }

        static bool Trusted(X509Certificate2 cert)
        {
            var store = new X509Store(StoreName.TrustedPeople, StoreLocation.LocalMachine);
            try
            {
                store.Open(OpenFlags.ReadOnly);
                return store.Certificates.Find(X509FindType.FindByThumbprint, cert.Thumbprint, false).Count > 0;
            }
            finally { store.Close(); }
        }

        static int PowerShell(string script, out string error)
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"" + script.Replace("\"", "\\\"") + "\"")
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
            using (var p = Process.Start(psi))
            {
                p.StandardOutput.ReadToEnd();
                error = p.StandardError.ReadToEnd().Trim();
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        static string Q(string s) { return "'" + s.Replace("'", "''") + "'"; }

        // Returns true when the Windows 11 menu entry is registered.
        public static bool Register()
        {
            string msix = Path.Combine(Dir, "RomanWallpaperShell.msix"), cer = Path.Combine(Dir, "RomanWallpaper.cer");
            if (!File.Exists(msix) || !File.Exists(cer)) { Store.Log("Menu package not found; keeping the classic menu entry."); return false; }
            try
            {
                var cert = new X509Certificate2(cer);
                if (!Trusted(cert))
                {
                    var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "certutil.exe"), "-f -addstore TrustedPeople \"" + cer + "\"")
                    { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
                    try { using (var p = Process.Start(psi)) p.WaitForExit(); }
                    catch (Win32Exception) { Store.Log("Certificate not trusted (UAC declined); the menu entry stays under 'Show more options'."); return false; }
                    if (!Trusted(cert)) { Store.Log("Certificate could not be trusted; keeping the classic menu entry."); return false; }
                }
                string err;
                int rc = PowerShell("$ErrorActionPreference='Stop'; Get-AppxPackage -Name " + Q(PackageName) + " | Remove-AppxPackage; "
                    + "Add-AppxPackage -Path " + Q(msix) + " -ExternalLocation " + Q(Dir), out err);
                if (rc != 0) { Store.Log("Menu package registration failed: " + err); return false; }
                // The package entry also shows under 'Show more options', so drop the classic duplicate.
                Registry.CurrentUser.DeleteSubKeyTree(ClassicKey, false);
                Store.Log("Windows 11 desktop menu entry registered.");
                return true;
            }
            catch (Exception ex) { Store.Log("Menu registration error: " + ex.Message); return false; }
        }

        public static void Unregister()
        {
            string err;
            if (PowerShell("Get-AppxPackage -Name " + Q(PackageName) + " | Remove-AppxPackage", out err) != 0) Store.Log("Menu package removal: " + err);
        }
    }
}
