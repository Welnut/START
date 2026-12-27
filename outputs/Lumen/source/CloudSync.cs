using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

public static class LumenCloudSync
{
    private const string CacheRoot = @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\Cache\DefaultAccount";
    private static readonly Regex TileIdRegex = new Regex(@"([A-Z])~([^\u0000-\u001f\u14ca]{2,220})\u14ca", RegexOptions.Compiled);

    private static readonly string[][] KnownFolders = new string[][]
    {
        new string[] { "{6D809377-6AF0-444B-8957-A3773F02200E}", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) },
        new string[] { "{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) },
        new string[] { "{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}", Environment.GetFolderPath(Environment.SpecialFolder.System) },
        new string[] { "{F38BF404-1D43-42F2-9305-67DE0B28FC23}", Environment.GetFolderPath(Environment.SpecialFolder.Windows) },
        new string[] { "{D65231B0-B2F1-4857-A4CE-A8E7C6EA7D27}", Environment.GetFolderPath(Environment.SpecialFolder.SystemX86) },
        new string[] { "{5E6C858F-0E22-4760-9AFE-EA3317B67173}", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) },
        new string[] { "{FDD39AD0-238F-46AF-ADB4-6C85480369C7}", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) },
        new string[] { "{B4BFCC3A-DB2C-424C-B029-7FE99A87C641}", Environment.GetFolderPath(Environment.SpecialFolder.Desktop) },
        new string[] { "{374DE290-123F-4565-9164-39C4925E467B}", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads") }
    };

    public static string ExpandKnownFolders(string path)
    {
        if (string.IsNullOrEmpty(path)) return "";
        string p = path.Trim();
        const string shellPrefix = "shell:AppsFolder\\";
        if (p.StartsWith(shellPrefix, StringComparison.OrdinalIgnoreCase))
        {
            p = p.Substring(shellPrefix.Length);
        }
        for (int i = 0; i < KnownFolders.Length; i++)
        {
            string guid = KnownFolders[i][0];
            string real = KnownFolders[i][1];
            if (!string.IsNullOrEmpty(real) && p.StartsWith(guid, StringComparison.OrdinalIgnoreCase))
            {
                p = real + p.Substring(guid.Length);
                break;
            }
        }
        return p;
    }

    public static byte[] ReadRawTileGridData()
    {
        try
        {
            using (var rootKey = Registry.CurrentUser.OpenSubKey(CacheRoot, false))
            {
                if (rootKey == null) return null;
                string[] names = rootKey.GetSubKeyNames();
                for (int i = 0; i < names.Length; i++)
                {
                    if (names[i].IndexOf("start.tilegrid", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        using (var cur = rootKey.OpenSubKey(names[i] + @"\Current", false))
                        {
                            if (cur == null) continue;
                            byte[] data = cur.GetValue("Data") as byte[];
                            if (data != null && data.Length > 0) return data;
                        }
                    }
                }
            }
        }
        catch { }
        return null;
    }

    public static string ComputeHash(byte[] data)
    {
        if (data == null || data.Length == 0) return "";
        using (var sha = SHA256.Create())
        {
            return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
        }
    }

    public static List<string> ParseTileIds(byte[] data)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (data == null || data.Length < 4) return result;

        for (int off = 0; off <= 1; off++)
        {
            int usable = data.Length - off;
            usable -= usable % 2;
            if (usable <= 0) continue;
            string s = Encoding.Unicode.GetString(data, off, usable);
            MatchCollection matches = TileIdRegex.Matches(s);
            for (int i = 0; i < matches.Count; i++)
            {
                string val = matches[i].Groups[2].Value.Trim();
                if (val.Length >= 2 && seen.Add(val))
                {
                    result.Add(val);
                }
            }
        }
        return result;
    }

    public static List<string> ReadCurrentIds(out string hash)
    {
        byte[] data = ReadRawTileGridData();
        hash = ComputeHash(data);
        return ParseTileIds(data);
    }

    public static HashSet<string> LoadSyncedSnapshot(string root, out bool hadSnapshot)
    {
        string path = Path.Combine(root, "cloudsync.txt");
        hadSnapshot = false;
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (string line in File.ReadAllLines(path, new UTF8Encoding(false, true)))
            {
                string trimmed = line.Trim();
                if (trimmed.Length > 0) set.Add(trimmed);
            }
            hadSnapshot = true;
        }
        catch (FileNotFoundException) { return set; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (DecoderFallbackException) { return null; }
        return set;
    }

    internal static bool CommitStagedSnapshot(string root, Guid transaction)
    {
        string staged = Path.Combine(root, transaction.ToString("N") + ".pending");
        string path = Path.Combine(root, "cloudsync.txt");
        try
        {
            if (File.Exists(path)) File.Replace(staged, path, null);
            else File.Move(staged, path);
            return true;
        }
        catch (FileNotFoundException) { return !File.Exists(staged); }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public static bool SaveSyncedSnapshot(string root, IEnumerable<string> ids, Guid? transaction = null)
    {
        string path = Path.Combine(root, transaction.HasValue ? transaction.Value.ToString("N") + ".pending" : "cloudsync.txt");
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var lines = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string id in ids)
            {
                if (string.IsNullOrWhiteSpace(id)) continue;
                string trimmed = id.Trim();
                if (seen.Add(trimmed)) lines.Add(trimmed);
            }
            File.WriteAllLines(tmp, lines.ToArray(), Encoding.UTF8);
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
