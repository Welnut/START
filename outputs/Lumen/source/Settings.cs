using System;
using System.IO;
using System.Xml.Linq;

public class LumenSettings
{
    // Appearance
    public int Transparency = 57;
    public const int DefaultGroupTitleFontSize = 13;
    public const int MinGroupTitleFontSize = 10;
    public const int MaxGroupTitleFontSize = 18;
    public int GroupTitleFontSize = DefaultGroupTitleFontSize;
    public const string DefaultBase = "#182438";
    public string TextMode="Auto";
    public string GlassBase = DefaultBase;
    public static string ParseBase(string input){
        if(input==null)return null;
        string hex=input.Trim();
        if(hex.StartsWith("#"))hex=hex.Substring(1);
        if(hex.Length!=6)return null;
        foreach(char c in hex)if(!Uri.IsHexDigit(c))return null;
        return "#"+hex.ToUpperInvariant();
    }
    public int GlassTone = 0;
    public int GlassHighlight = 100;
    public int GlassRim = 100;
    public int GlassTile = 100;
    public bool KeepMenuOpen;
    public bool DynamicGlint;
    public bool ShowTopOpacity = false;
    public bool ShowFooterHints = false;
    public string WindowPosition = "Center"; // "Center", "Left", "FollowStart"
    public bool DynamicTaskbarGlass = true;

    // Start Menu Integration
    public bool ResidentInTray = true;
    public bool ShowTrayIcon = false;
    public bool HideOnDeactivate = true;
    public bool HideOnLaunch = true;
    public bool InterceptWinKey = true;
    public bool InterceptStartButton = true;
    public bool HookTaskbarContextMenu = true;
    public bool SyncWindowsStartPins = true;
    public bool EnableGlobalHotkey = true;
    public bool AutoStart = false;

    // Power & Account
    public string PowerMode = "Menu"; // "Menu", "Confirm", "NativeDialog"
    public bool ShowSleep = true;
    public bool ShowHibernate = false;
    public bool ShowLock = true;
    public bool ShowSignOut = true;

    public static int Clamp(int value, int min, int max)
    {
        if (value < min) return min;
        if (value > max) return max;
        return value;
    }

    private static int ReadInt(XElement doc, string key, int fallback)
    {
        int value;
        return int.TryParse((string)doc.Attribute(key), out value) ? value : fallback;
    }

    private void NormalizeGlass()
    {
        GlassTone = Clamp(GlassTone, -100, 100);
        GlassHighlight = Clamp(GlassHighlight, 0, 200);
        GlassRim = Clamp(GlassRim, 0, 200);
        GlassTile = Clamp(GlassTile, 0, 200);
    }

    private static string NormalizePosition(string value)
    {
        if (value == "Left" || value == "FollowStart") return value;
        return "Center";
    }

    private static string NormalizePowerMode(string value)
    {
        if (value == "Confirm" || value == "NativeDialog") return value;
        return "Menu";
    }

    private static bool ReadBool(XElement doc, string key, bool fallback)
    {
        string raw = (string)doc.Attribute(key);
        if (raw == null) return fallback;
        raw = raw.Trim();
        if (raw == "1") return true;
        if (raw == "0") return false;
        bool value;
        return bool.TryParse(raw, out value) ? value : fallback;
    }

    private bool loaded;
    private XElement original;
    private XElement lastSaved;
    internal bool ReadOnly { get; private set; }
    internal Action SaveFailed;

    private static XElement ReadDocument(string path)
    {
        try
        {
            using (var stream = File.OpenRead(path))
            {
                var doc = XElement.Load(stream);
                if (doc.Name != "settings") throw new InvalidDataException("Invalid settings root");
                return doc;
            }
        }
        catch (FileNotFoundException) { return null; }
    }

    private XElement LoadDocument(string path)
    {
        try { return ReadDocument(path); }
        catch (IOException) { ReadOnly = true; }
        catch (InvalidDataException) { ReadOnly = true; }
        catch (UnauthorizedAccessException) { ReadOnly = true; }
        catch (System.Xml.XmlException) { ReadOnly = true; }
        return null;
    }

    public static LumenSettings Load(string root)
    {
        var s = new LumenSettings { loaded = true };
        string path = Path.Combine(root, "settings.xml");
        // A failed read keeps this session read-only even if the lock later clears.
        var doc = s.LoadDocument(path) ?? s.LoadDocument(path + ".bak");
        if (doc != null)
        {
            s.original = doc;
            int tr = ReadInt(doc, "transparency", s.Transparency);
            s.Transparency = Clamp(tr, 20, 90);
            s.GroupTitleFontSize = Clamp(ReadInt(doc, "groupTitleFontSize", s.GroupTitleFontSize), MinGroupTitleFontSize, MaxGroupTitleFontSize);
            string ink = (string)doc.Attribute("textMode");
            s.TextMode = ink == "Light" || ink == "Dark" ? ink : "Auto";
            s.GlassBase = ParseBase((string)doc.Attribute("glassBase")) ?? DefaultBase;
            s.GlassTone = ReadInt(doc, "glassTone", s.GlassTone);
            s.GlassHighlight = ReadInt(doc, "glassHighlight", s.GlassHighlight);
            s.GlassRim = ReadInt(doc, "glassRim", s.GlassRim);
            s.GlassTile = ReadInt(doc, "glassTile", s.GlassTile);
            s.NormalizeGlass();
            s.KeepMenuOpen = ReadBool(doc, "keepMenuOpen", false);
            s.DynamicGlint = ReadBool(doc, "dynamicGlint", false);
            s.ShowTopOpacity = ReadBool(doc, "showTopOpacity", s.ShowTopOpacity);
            s.ShowFooterHints = ReadBool(doc, "showFooterHints", s.ShowFooterHints);
            s.WindowPosition = NormalizePosition((string)doc.Attribute("windowPosition"));
            s.DynamicTaskbarGlass = ReadBool(doc, "dynamicTaskbarGlass", s.DynamicTaskbarGlass);

            s.ResidentInTray = ReadBool(doc, "residentInTray", s.ResidentInTray);
            s.ShowTrayIcon = ReadBool(doc, "showTrayIcon", s.ShowTrayIcon);
            s.HideOnDeactivate = ReadBool(doc, "hideOnDeactivate", s.HideOnDeactivate);
            s.HideOnLaunch = ReadBool(doc, "hideOnLaunch", s.HideOnLaunch);
            s.InterceptWinKey = ReadBool(doc, "interceptWinKey", s.InterceptWinKey);
            s.InterceptStartButton = ReadBool(doc, "interceptStartButton", s.InterceptStartButton);
            s.HookTaskbarContextMenu = ReadBool(doc, "hookTaskbarContextMenu", s.HookTaskbarContextMenu);
            s.SyncWindowsStartPins = ReadBool(doc, "syncWindowsStartPins", s.SyncWindowsStartPins);
            s.EnableGlobalHotkey = ReadBool(doc, "enableGlobalHotkey", s.EnableGlobalHotkey);
            s.AutoStart = ReadBool(doc, "autoStart", s.AutoStart);

            s.PowerMode = NormalizePowerMode((string)doc.Attribute("powerMode"));
            s.ShowSleep = ReadBool(doc, "showSleep", s.ShowSleep);
            s.ShowHibernate = ReadBool(doc, "showHibernate", s.ShowHibernate);
            s.ShowLock = ReadBool(doc, "showLock", s.ShowLock);
            s.ShowSignOut = ReadBool(doc, "showSignOut", s.ShowSignOut);
            s.lastSaved = s.ToDocument();
        }
        else if (!s.ReadOnly)
        {
            string glassPath = Path.Combine(root, "glass.txt");
            try
            {
                int value;
                if (int.TryParse(File.ReadAllText(glassPath).Trim(), out value))
                    s.Transparency = Clamp(value, 20, 90);
            }
            catch (FileNotFoundException) { }
            catch (IOException) { s.ReadOnly = true; }
            catch (UnauthorizedAccessException) { s.ReadOnly = true; }
        }
        if (s.ReadOnly) s.SyncWindowsStartPins = false;
        return s;
    }

    private XElement ToDocument()
    {
        Transparency = Clamp(Transparency, 20, 90);
        GroupTitleFontSize = Clamp(GroupTitleFontSize, MinGroupTitleFontSize, MaxGroupTitleFontSize);
        NormalizeGlass();
        WindowPosition = NormalizePosition(WindowPosition);
        PowerMode = NormalizePowerMode(PowerMode);

        return new XElement("settings",
            new XAttribute("transparency", Transparency),
            new XAttribute("groupTitleFontSize", GroupTitleFontSize),
            new XAttribute("textMode",TextMode),
            new XAttribute("glassBase",ParseBase(GlassBase)??DefaultBase),
            new XAttribute("glassTone", GlassTone),
            new XAttribute("glassHighlight", GlassHighlight),
            new XAttribute("glassRim", GlassRim),
            new XAttribute("glassTile", GlassTile),
            new XAttribute("keepMenuOpen", KeepMenuOpen),
            new XAttribute("dynamicGlint", DynamicGlint),
            new XAttribute("showTopOpacity", ShowTopOpacity),
            new XAttribute("showFooterHints", ShowFooterHints),
            new XAttribute("windowPosition", WindowPosition),
            new XAttribute("dynamicTaskbarGlass", DynamicTaskbarGlass),
            new XAttribute("residentInTray", ResidentInTray),
            new XAttribute("showTrayIcon", ShowTrayIcon),
            new XAttribute("hideOnDeactivate", HideOnDeactivate),
            new XAttribute("hideOnLaunch", HideOnLaunch),
            new XAttribute("interceptWinKey", InterceptWinKey),
            new XAttribute("interceptStartButton", InterceptStartButton),
            new XAttribute("hookTaskbarContextMenu", HookTaskbarContextMenu),
            new XAttribute("syncWindowsStartPins", SyncWindowsStartPins),
            new XAttribute("enableGlobalHotkey", EnableGlobalHotkey),
            new XAttribute("autoStart", AutoStart),
            new XAttribute("powerMode", PowerMode),
            new XAttribute("showSleep", ShowSleep),
            new XAttribute("showHibernate", ShowHibernate),
            new XAttribute("showLock", ShowLock),
            new XAttribute("showSignOut", ShowSignOut));
    }

    public void Save(string root)
    {
        if (!ReadOnly)
        {
            try
            {
                SaveCore(root);
                return;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (InvalidDataException) { }
            catch (System.Xml.XmlException) { }
        }
        if (SaveFailed != null) SaveFailed();
    }

    private void SaveCore(string root)
    {
        var doc = ToDocument();
        string path = Path.Combine(root, "settings.xml");
        if (XNode.DeepEquals(lastSaved, doc) && File.Exists(path)) return;

        var current = ReadDocument(path);
        if (loaded && current != null && !XNode.DeepEquals(original, current))
            throw new IOException("Settings changed on disk");

        // Retain fields written by other builds.
        var source = original ?? current;
        var merged = source == null ? new XElement("settings") : new XElement(source);
        foreach (var attr in doc.Attributes()) merged.SetAttributeValue(attr.Name, attr.Value);
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            merged.Save(tmp);
            if (current != null) File.Replace(tmp, path, path + ".bak");
            else File.Move(tmp, path);
            loaded = true;
            original = merged;
            lastSaved = doc;
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }

        try { File.WriteAllText(Path.Combine(root, "glass.txt"), Transparency.ToString()); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public void ResetDefaults()
    {
        Transparency = 57;
        GroupTitleFontSize = DefaultGroupTitleFontSize;
        TextMode="Auto";
        GlassBase=DefaultBase;
        GlassTone = 0;
        GlassHighlight = 100;
        GlassRim = 100;
        GlassTile = 100;
        KeepMenuOpen = false;
        DynamicGlint = false;
        ShowTopOpacity = false;
        ShowFooterHints = false;
        WindowPosition = "Center";
        DynamicTaskbarGlass = true;

        ResidentInTray = true;
        ShowTrayIcon = false;
        HideOnDeactivate = true;
        HideOnLaunch = true;
        InterceptWinKey = true;
        InterceptStartButton = true;
        HookTaskbarContextMenu = true;
        SyncWindowsStartPins = true;
        EnableGlobalHotkey = true;
        AutoStart = false;

        PowerMode = "Menu";
        ShowSleep = true;
        ShowHibernate = false;
        ShowLock = true;
        ShowSignOut = true;
    }

    public void DisableAllTakeover()
    {
        InterceptWinKey = false;
        InterceptStartButton = false;
        HookTaskbarContextMenu = false;
        AutoStart = false;
    }
}
