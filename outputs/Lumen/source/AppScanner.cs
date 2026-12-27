using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;

public static class LumenAppScanner
{
    private sealed class CatalogEntry
    {
        public string Folder;
        public int Rank;
        public string Label;
    }

    private static readonly string[] UninstallKeywords = new string[]
    {
        "卸载", "uninstall", "uninst", "remove "
    };

    private static readonly string[] DocKeywords = new string[]
    {
        "帮助", "文档", "说明", "手册", "发行说明", "官方网站", "官网",
        "manual", "readme", "release notes", "help", "documentation", "website"
    };

    private static readonly string[] DefaultFallbackApps = new string[]
    {
        "设置", "Settings", "文件资源管理器", "File Explorer",
        "Microsoft Edge", "Microsoft Store", "计算器", "Calculator",
        "记事本", "Notepad", "画图", "Paint", "终端", "Terminal"
    };

    private static void WriteAtomicUtf8(string path, IEnumerable<string> lines)
    {
        string dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
        string tmp = path + ".tmp";
        var utf8NoBom = new UTF8Encoding(false);
        File.WriteAllLines(tmp, lines.ToArray(), utf8NoBom);
        if (File.Exists(path)) File.Replace(tmp, path, null);
        else File.Move(tmp, path);
    }

    private static Dictionary<string, string> BuildShortcutFolderMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string[] roots = new string[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Start Menu\Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows\Start Menu\Programs")
        };

        for (int r = 0; r < roots.Length; r++)
        {
            string root = roots[r];
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
            try
            {
                string[] subdirs = Directory.GetDirectories(root);
                for (int d = 0; d < subdirs.Length; d++)
                {
                    string topFolder = Path.GetFileName(subdirs[d]);
                    if (string.IsNullOrWhiteSpace(topFolder)) continue;
                    if (string.Equals(topFolder, "Startup", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(topFolder, "启动", StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        foreach (string lnk in Directory.GetFiles(subdirs[d], "*.lnk", SearchOption.AllDirectories))
                        {
                            string stem = Path.GetFileNameWithoutExtension(lnk);
                            if (!string.IsNullOrWhiteSpace(stem) && !map.ContainsKey(stem))
                            {
                                map[stem] = topFolder;
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }
        return map;
    }

    private static int InferRank(string name, string target)
    {
        string ln = (name ?? "").ToLowerInvariant();
        string lt = (target ?? "").ToLowerInvariant();
        for (int i = 0; i < UninstallKeywords.Length; i++)
        {
            if (ln.Contains(UninstallKeywords[i]) || lt.Contains(UninstallKeywords[i])) return 99;
        }
        if (lt.StartsWith(@"shell:appsfolder\http://") || lt.StartsWith(@"shell:appsfolder\https://")) return 60;
        for (int i = 0; i < DocKeywords.Length; i++)
        {
            if (ln.Contains(DocKeywords[i])) return 60;
        }
        return 0;
    }

    private static Dictionary<string, CatalogEntry> LoadExistingCatalog(string path)
    {
        var map = new Dictionary<string, CatalogEntry>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return map;
        try
        {
            foreach (string line in File.ReadLines(path))
            {
                string[] p = line.Split('\t');
                if (p.Length < 4 || string.IsNullOrEmpty(p[0])) continue;
                int score = 0;
                int.TryParse(p[2], out score);
                if (!map.ContainsKey(p[0]))
                {
                    map[p[0]] = new CatalogEntry { Folder = p[1], Rank = score, Label = p[3] };
                }
            }
        }
        catch { }
        return map;
    }

    public static int ScanToFiles(string dataRoot, bool preserveExistingCatalog)
    {
        if (string.IsNullOrEmpty(dataRoot)) return 0;
        if (!Directory.Exists(dataRoot)) Directory.CreateDirectory(dataRoot);

        var discovered = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        object shell = null;
        object folder = null;
        object items = null;
        try
        {
            Type shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType == null) return 0;
            shell = Activator.CreateInstance(shellType);
            folder = shellType.InvokeMember("NameSpace", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { "shell:AppsFolder" });
            if (folder == null) return 0;
            items = folder.GetType().InvokeMember("Items", System.Reflection.BindingFlags.InvokeMethod, null, folder, null);
            if (items == null) return 0;

            var enumObj = items as System.Collections.IEnumerable;
            if (enumObj != null)
            {
                foreach (object item in enumObj)
                {
                    try
                    {
                        string name = Convert.ToString(item.GetType().InvokeMember("Name", System.Reflection.BindingFlags.GetProperty, null, item, null));
                        string path = Convert.ToString(item.GetType().InvokeMember("Path", System.Reflection.BindingFlags.GetProperty, null, item, null));
                        if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(path))
                        {
                            name = name.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
                            path = path.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
                            string target = path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
                                ? path
                                : ("shell:AppsFolder\\" + path);
                            if (!discovered.ContainsKey(target))
                            {
                                discovered[target] = name;
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        if (item != null && Marshal.IsComObject(item))
                        {
                            try { Marshal.ReleaseComObject(item); } catch { }
                        }
                    }
                }
            }
        }
        catch
        {
            return 0;
        }
        finally
        {
            if (items != null && Marshal.IsComObject(items)) try { Marshal.ReleaseComObject(items); } catch { }
            if (folder != null && Marshal.IsComObject(folder)) try { Marshal.ReleaseComObject(folder); } catch { }
            if (shell != null && Marshal.IsComObject(shell)) try { Marshal.ReleaseComObject(shell); } catch { }
        }

        if (discovered.Count == 0) return 0;

        string appsPath = Path.Combine(dataRoot, "apps.tsv");
        string catalogPath = Path.Combine(dataRoot, "catalog.tsv");
        var existingCatalog = preserveExistingCatalog ? LoadExistingCatalog(catalogPath) : new Dictionary<string, CatalogEntry>(StringComparer.OrdinalIgnoreCase);
        var folderMap = BuildShortcutFolderMap();

        var ordered = discovered.OrderBy(kv => kv.Value, StringComparer.CurrentCultureIgnoreCase).ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).ToList();
        var appLines = new List<string>(ordered.Count);
        var catLines = new List<string>(ordered.Count);

        for (int i = 0; i < ordered.Count; i++)
        {
            string target = ordered[i].Key;
            string name = ordered[i].Value;
            appLines.Add(name + "\t" + target);

            CatalogEntry prev;
            if (existingCatalog.TryGetValue(target, out prev))
            {
                catLines.Add(target + "\t" + (prev.Folder ?? "") + "\t" + prev.Rank + "\t" + (string.IsNullOrEmpty(prev.Label) ? name : prev.Label));
            }
            else
            {
                string folderName = "";
                folderMap.TryGetValue(name, out folderName);
                if (folderName == null) folderName = "";
                int rank = InferRank(name, target);
                catLines.Add(target + "\t" + folderName + "\t" + rank + "\t" + name);
            }
        }

        WriteAtomicUtf8(appsPath, appLines);
        WriteAtomicUtf8(catalogPath, catLines);
        return ordered.Count;
    }

    public static void CreateDefaultPinsIfMissing(string dataRoot, List<Tile> apps)
    {
        if (string.IsNullOrEmpty(dataRoot)) return;
        string pinsPath = Path.Combine(dataRoot, "pins.xml");
        if (File.Exists(pinsPath)) return;
        if (!Directory.Exists(dataRoot)) Directory.CreateDirectory(dataRoot);

        var imported = new List<Tile>();
        var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        byte[] raw = LumenCloudSync.ReadRawTileGridData();
        List<string> cloudIds = LumenCloudSync.ParseTileIds(raw);

        for (int i = 0; i < cloudIds.Count; i++)
        {
            string id = cloudIds[i];
            string expanded = LumenCloudSync.ExpandKnownFolders(id).ToLowerInvariant();
            Tile match = apps.FirstOrDefault(a =>
                string.Equals(LumenCloudSync.ExpandKnownFolders(a.Target).ToLowerInvariant(), expanded, StringComparison.OrdinalIgnoreCase));
            if (match != null && seenTargets.Add(match.Target))
            {
                imported.Add(new Tile("", match.Name, match.Target, match.Icon));
            }
            else if (id.Length >= 3 && id[1] == ':' && id[2] == '\\' && (File.Exists(id) || Directory.Exists(id)))
            {
                string nm = Path.GetFileNameWithoutExtension(id);
                if (string.IsNullOrWhiteSpace(nm)) nm = id;
                if (seenTargets.Add(id))
                {
                    imported.Add(new Tile("", nm, id, File.Exists(id) ? id : ""));
                }
            }
        }

        if (imported.Count == 0)
        {
            for (int i = 0; i < DefaultFallbackApps.Length; i++)
            {
                string want = DefaultFallbackApps[i];
                Tile match = apps.FirstOrDefault(a => string.Equals(a.Name, want, StringComparison.OrdinalIgnoreCase));
                if (match != null && seenTargets.Add(match.Target))
                {
                    imported.Add(new Tile("", match.Name, match.Target, match.Icon));
                }
            }
        }

        var doc = new XElement("pins");
        int idx = 0;
        for (int i = 0; i < imported.Count && i < 10; i++)
        {
            var t = imported[i];
            doc.Add(new XElement("i", new XAttribute("g", "常用应用"), new XAttribute("n", t.Name), new XAttribute("t", t.Target), new XAttribute("i", t.Icon ?? ""), new XAttribute("w", "0")));
            idx++;
        }
        bool hasMore = imported.Count > 10;
        for (int i = 10; i < imported.Count && i < 20; i++)
        {
            var t = imported[i];
            doc.Add(new XElement("i", new XAttribute("g", "更多应用"), new XAttribute("n", t.Name), new XAttribute("t", t.Target), new XAttribute("i", t.Icon ?? ""), new XAttribute("w", "0")));
            idx++;
        }
        for (int i = 20; i < imported.Count; i++)
        {
            var t = imported[i];
            doc.Add(new XElement("i", new XAttribute("g", "__standalone__"), new XAttribute("n", t.Name), new XAttribute("t", t.Target), new XAttribute("i", t.Icon ?? ""), new XAttribute("w", "0")));
        }

        doc.Add(new XElement("group", new XAttribute("name", "常用"), new XAttribute("title", "最近使用"), new XAttribute("lane", 0), new XAttribute("cols", 5), new XAttribute("rows", 1)));
        doc.Add(new XElement("group", new XAttribute("name", "常用应用"), new XAttribute("title", "常用应用"), new XAttribute("lane", 0), new XAttribute("cols", 5), new XAttribute("rows", 2)));
        if (hasMore)
        {
            doc.Add(new XElement("group", new XAttribute("name", "更多应用"), new XAttribute("title", "更多应用"), new XAttribute("lane", 1), new XAttribute("cols", 5), new XAttribute("rows", 2)));
        }

        string tmp = pinsPath + ".tmp";
        doc.Save(tmp);
        if (File.Exists(pinsPath)) File.Replace(tmp, pinsPath, null);
        else File.Move(tmp, pinsPath);

        if (cloudIds.Count > 0)
        {
            LumenCloudSync.SaveSyncedSnapshot(dataRoot, cloudIds);
        }
    }
}
