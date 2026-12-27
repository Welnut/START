using System;
using System.IO;
using System.Xml.Linq;

public class LumenSettings
{
    // Appearance
    public int Transparency = 57;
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

    public static LumenSettings Load(string root)
    {
        var s = new LumenSettings();
        string path = Path.Combine(root, "settings.xml");
        string glassPath = Path.Combine(root, "glass.txt");

        if (File.Exists(path))
        {
            try
            {
                var doc = XElement.Load(path);
                int tr = (int?)doc.Attribute("transparency") ?? s.Transparency;
                s.Transparency = Clamp(tr, 20, 90);
                string ink=(string)doc.Attribute("textMode");
                s.TextMode=ink=="Light"||ink=="Dark"?ink:"Auto";
                s.GlassBase=ParseBase((string)doc.Attribute("glassBase"))??DefaultBase;
                s.GlassTone = ReadInt(doc, "glassTone", s.GlassTone);
                s.GlassHighlight = ReadInt(doc, "glassHighlight", s.GlassHighlight);
                s.GlassRim = ReadInt(doc, "glassRim", s.GlassRim);
                s.GlassTile = ReadInt(doc, "glassTile", s.GlassTile);
                s.NormalizeGlass();
                s.KeepMenuOpen = (bool?)doc.Attribute("keepMenuOpen") ?? false;
                s.DynamicGlint = (bool?)doc.Attribute("dynamicGlint") ?? false;
                s.ShowTopOpacity = (bool?)doc.Attribute("showTopOpacity") ?? s.ShowTopOpacity;
                s.ShowFooterHints = (bool?)doc.Attribute("showFooterHints") ?? s.ShowFooterHints;
                s.WindowPosition = NormalizePosition((string)doc.Attribute("windowPosition"));
                s.DynamicTaskbarGlass = (bool?)doc.Attribute("dynamicTaskbarGlass") ?? s.DynamicTaskbarGlass;

                s.ResidentInTray = (bool?)doc.Attribute("residentInTray") ?? s.ResidentInTray;
                s.ShowTrayIcon = (bool?)doc.Attribute("showTrayIcon") ?? s.ShowTrayIcon;
                s.HideOnDeactivate = (bool?)doc.Attribute("hideOnDeactivate") ?? s.HideOnDeactivate;
                s.HideOnLaunch = (bool?)doc.Attribute("hideOnLaunch") ?? s.HideOnLaunch;
                s.InterceptWinKey = (bool?)doc.Attribute("interceptWinKey") ?? s.InterceptWinKey;
                s.InterceptStartButton = (bool?)doc.Attribute("interceptStartButton") ?? s.InterceptStartButton;
                s.HookTaskbarContextMenu = (bool?)doc.Attribute("hookTaskbarContextMenu") ?? s.HookTaskbarContextMenu;
                s.SyncWindowsStartPins = (bool?)doc.Attribute("syncWindowsStartPins") ?? s.SyncWindowsStartPins;
                s.EnableGlobalHotkey = (bool?)doc.Attribute("enableGlobalHotkey") ?? s.EnableGlobalHotkey;
                s.AutoStart = (bool?)doc.Attribute("autoStart") ?? s.AutoStart;

                s.PowerMode = NormalizePowerMode((string)doc.Attribute("powerMode"));
                s.ShowSleep = (bool?)doc.Attribute("showSleep") ?? s.ShowSleep;
                s.ShowHibernate = (bool?)doc.Attribute("showHibernate") ?? s.ShowHibernate;
                s.ShowLock = (bool?)doc.Attribute("showLock") ?? s.ShowLock;
                s.ShowSignOut = (bool?)doc.Attribute("showSignOut") ?? s.ShowSignOut;
            }
            catch
            {
                // Fall back to defaults on malformed XML
            }
        }
        else if (File.Exists(glassPath))
        {
            try
            {
                int v;
                if (int.TryParse(File.ReadAllText(glassPath).Trim(), out v))
                {
                    s.Transparency = Clamp(v, 20, 90);
                }
            }
            catch (IOException)
            {
            }
        }

        return s;
    }

    public void Save(string root)
    {
        Transparency = Clamp(Transparency, 20, 90);
        NormalizeGlass();
        WindowPosition = NormalizePosition(WindowPosition);
        PowerMode = NormalizePowerMode(PowerMode);

        string path = Path.Combine(root, "settings.xml");
        string tmp = path + ".tmp";
        var doc = new XElement("settings",
            new XAttribute("transparency", Transparency),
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

        doc.Save(tmp);
        if (File.Exists(path))
            File.Replace(tmp, path, null);
        else
            File.Move(tmp, path);

        try
        {
            File.WriteAllText(Path.Combine(root, "glass.txt"), Transparency.ToString());
        }
        catch (IOException)
        {
        }
    }

    public void ResetDefaults()
    {
        Transparency = 57;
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
