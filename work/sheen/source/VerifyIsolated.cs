using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

class VerifyIntegration
{
    static void Check(bool cond, string msg)
    {
        if (!cond) throw new Exception("FAIL: " + msg);
        Console.WriteLine("PASS: " + msg);
    }

    static bool HasFoldArrow(DependencyObject node)
    {
        var label = node as TextBlock;
        if (label != null) return label.Text == "\uE70D";
        return LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>().Any(HasFoldArrow);
    }

    static string[] MenuLabels(ContextMenu m)
    {
        return m.Items.OfType<MenuItem>().Select(i => (string)i.Header).ToArray();
    }

    private static void SeedLayout(string root)
    {
        var pins = new System.Xml.Linq.XElement("pins");
        var apps = new System.Collections.Generic.List<string>();
        Action<string,string,string> add = delegate(string group, string name, string target)
        {
            apps.Add(name + "\t" + target);
            if (group != null)
                pins.Add(new System.Xml.Linq.XElement("i",
                    new System.Xml.Linq.XAttribute("g",group),
                    new System.Xml.Linq.XAttribute("n",name),
                    new System.Xml.Linq.XAttribute("t",target)));
        };
        foreach (string name in new[]{"飞书","百度网盘","Anytxt Searcher 1.3","Godot_v4.6.1-stable_mono_win64"})
            add("工具",name,Path.Combine(root,name+".exe"));
        add("常用","Obsidian", Path.Combine(root,"Obsidian.exe"));
        add("浏览器","Chrome",@"C:\Program Files\Google\Chrome\Application\chrome.exe");
        add("创作","Gemini",Path.Combine(root,"Gemini.exe"));
        add("系统","Terminal",@"shell:AppsFolder\Microsoft.WindowsTerminal_8wekyb3d8bbwe!App");
        add("系统","文件资源管理器",@"C:\Windows\explorer.exe");
        add("Game","鸣潮",@"C:\TestGames\Waves\launcher.exe");
        add("Game","莉莉丝启动器",@"C:\TestGames\Lilith\launcher.exe");
        add("Game","Steam",@"C:\TestGames\Steam\Steam.exe");
        foreach(string name in new[]{"Visual Studio","Visual Studio Code","Clash Verge","Clash for Windows"})
            add("Dev",name,Path.Combine(root,name+".exe"));
        for(int i=0;i<30;i++) add(null,"Example "+i,Path.Combine(root,"Example"+i+".exe"));
        File.WriteAllLines(Path.Combine(root,"apps.tsv"),apps);
        File.WriteAllText(Path.Combine(root,"catalog.tsv"),"");
        pins.Save(Path.Combine(root,"pins.xml"));
    }

    // Exercise the real dispatcher with all global input hooks disabled.
    static void VerifyWatchdog(Lumen win)
    {
        var options = new LumenSettings { InterceptWinKey = false, InterceptStartButton = false,
            HookTaskbarContextMenu = false, HideOnDeactivate = false, ShowTrayIcon = false };
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        using (var shell = new LumenShellIntegration(win, win.Dispatcher, options, null, null, null, null))
        using (var entered = new System.Threading.ManualResetEvent(false))
        using (var release = new System.Threading.ManualResetEvent(false))
        {
            var type = shell.GetType();
            var logPath = (string)type.GetField("_inputLog",flags).GetValue(shell);
            shell.LogMenuIssue("isolated mutual exclusion");
            shell.LogMenuIssue("duplicate suppressed");
            Check(System.Threading.SpinWait.SpinUntil(delegate {
                try { return File.ReadAllText(logPath).Contains("menu isolated mutual exclusion"); }
                catch(IOException) { return false; }
            },3000),"Menu diagnostic written asynchronously");
            Check(!File.ReadAllText(logPath).Contains("duplicate suppressed"),"Duplicate menu diagnostics are throttled");
            type.GetMethod("RefreshStartBounds", flags).Invoke(shell, null);
            var cached = (Array)type.GetField("_startBounds",flags).GetValue(shell);
            Check(cached.Length>0,"Start diagnostics independent of taskbar context menu");
            type.GetMethod("ConfigureInput", flags).Invoke(shell, null);
            var workerField = type.GetField("_worker", flags);
            var worker = workerField.GetValue(shell);
            var pumpField = worker.GetType().GetField("_inputPump", flags);
            Check(System.Threading.SpinWait.SpinUntil(() => pumpField.GetValue(worker) != null, 3000), "Input dispatcher starts");
            var pump = (System.Windows.Threading.Dispatcher)pumpField.GetValue(worker);
            pump.BeginInvoke(new Action(delegate { entered.Set(); release.WaitOne(5000); }));
            try
            {
                Check(entered.WaitOne(3000), "Simulated dispatcher stall reached");
                var probe = type.GetMethod("CheckWorker", flags);
                probe.Invoke(shell, new object[] { null });
                Check(workerField.GetValue(shell) == worker, "One delayed probe does not replace worker");
                worker.GetType().GetField("_probeStarted", flags).SetValue(worker,
                    System.Diagnostics.Stopwatch.GetTimestamp() - 90L * System.Diagnostics.Stopwatch.Frequency);
                probe.Invoke(shell, new object[] { null });
                var replacement = workerField.GetValue(shell);
                Check(replacement != worker && System.Threading.SpinWait.SpinUntil(() => pumpField.GetValue(replacement) != null, 3000),
                    "Independent watchdog replaces stalled input dispatcher");
                Check(!shell.IsKeyboardHookActive && !shell.IsMouseHookActive, "Watchdog respects disabled input");
            }
            finally
            {
                release.Set();
                Check(System.Threading.SpinWait.SpinUntil(() => pump.HasShutdownFinished, 3000), "Retired dispatcher shuts down after unblock");
            }
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        if(args.Length!=1 || !args[0].StartsWith("--data-dir=",StringComparison.Ordinal)) return 2;
        string root = Path.GetFullPath(args[0].Substring("--data-dir=".Length));
        if (!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(root), "^VerifyData-[0-9a-f]{32}$")
            || !Directory.Exists(root) || Directory.EnumerateFileSystemEntries(root).Any()) return 2;
        string tempDir=Directory.CreateDirectory(Path.Combine(root,"settings-tests")).FullName;
        try
        {
            // 1. Settings migration from glass.txt
            File.WriteAllText(Path.Combine(tempDir, "glass.txt"), "42");
            var s = LumenSettings.Load(tempDir);
            Check(s.Transparency == 42, "Migrated transparency from glass.txt == 42");
            Check(!s.ShowTopOpacity, "Default ShowTopOpacity is false");
            Check(!s.ShowFooterHints, "Default ShowFooterHints is false");
            Check(!s.ShowTrayIcon, "Default ShowTrayIcon is false");
            Check(s.InterceptWinKey && s.InterceptStartButton && s.ResidentInTray, "Default EP-style takeover & tray flags enabled");

            // 2. Settings XML roundtrip
            Check(s.GroupTitleFontSize == 13, "Legacy settings retain the original group title size");
            s.GroupTitleFontSize = 18;
            s.Transparency = 73;
            s.ShowTopOpacity = true;
            s.ShowFooterHints = true;
            s.ShowTrayIcon = true;
            s.WindowPosition = "FollowStart";
            s.PowerMode = "Confirm";
            s.ShowHibernate = true;
            s.ShowSleep = false;
            s.AutoStart = true;
            s.HookTaskbarContextMenu = false;
            s.DynamicTaskbarGlass = false;
            s.Save(tempDir);

            var s2 = LumenSettings.Load(tempDir);
            Check(s2.GroupTitleFontSize == 18, "Group title size survives restart");
            Check(s2.Transparency == 73, "Roundtrip Transparency == 73");
            Check(s2.ShowTopOpacity && s2.ShowFooterHints && s2.ShowTrayIcon, "Roundtrip ShowTopOpacity, ShowFooterHints & ShowTrayIcon");
            Check(s2.WindowPosition == "FollowStart", "Roundtrip WindowPosition == FollowStart");
            Check(s2.PowerMode == "Confirm", "Roundtrip PowerMode == Confirm");
            Check(s2.ShowHibernate && !s2.ShowSleep, "Roundtrip ShowHibernate & ShowSleep");
            Check(s2.AutoStart, "Roundtrip AutoStart");
            Check(!s2.HookTaskbarContextMenu, "Roundtrip HookTaskbarContextMenu == false");
            Check(!s2.DynamicTaskbarGlass, "Roundtrip DynamicTaskbarGlass == false");
            Check(File.ReadAllText(Path.Combine(tempDir, "glass.txt")).Trim() == "73", "Synced legacy glass.txt == 73");

            // 3. DisableAllTakeover & ResetDefaults
            s2.DisableAllTakeover();
            Check(!s2.InterceptWinKey && !s2.InterceptStartButton && !s2.HookTaskbarContextMenu && !s2.AutoStart, "DisableAllTakeover clears hooks, taskbar menu & autostart");
            s2.ResetDefaults();
            Check(s2.Transparency == 57 && !s2.ShowTopOpacity && !s2.ShowFooterHints && !s2.ShowTrayIcon && s2.InterceptWinKey && s2.HookTaskbarContextMenu && s2.DynamicTaskbarGlass && s2.WindowPosition == "Center" && s2.PowerMode == "Menu", "ResetDefaults restores all fields");

            string damagedDir = Directory.CreateDirectory(Path.Combine(tempDir, "faults")).FullName;
            string damagedPath = Path.Combine(damagedDir, "settings.xml");
            File.WriteAllText(damagedPath, "<settings transparency='bad' keepMenuOpen='invalid' interceptWinKey='false' glassTile='135' />");
            var repairedSettings = LumenSettings.Load(damagedDir);
            Check(!repairedSettings.InterceptWinKey && repairedSettings.GlassTile == 135, "Invalid fields do not discard unrelated preferences");
            repairedSettings.ShowHibernate = !repairedSettings.ShowHibernate;
            repairedSettings.Save(damagedDir);
            Check(File.ReadAllText(damagedPath + ".bak").Contains("transparency='bad'"), "Settings backup preserves original bytes");
            Check(!LumenSettings.Load(damagedDir).InterceptWinKey, "Saving repaired settings preserves disabled takeover");
            string intact = File.ReadAllText(damagedPath);
            LumenSettings unavailable;
            using (File.Open(damagedPath, FileMode.Open, FileAccess.Read, FileShare.None))
                unavailable = LumenSettings.Load(damagedDir);
            try { unavailable.Save(damagedDir); } catch (IOException) { }
            Check(File.ReadAllText(damagedPath) == intact, "Failed load cannot overwrite preferences after unlock");

            // 4. Account API
            string name = LumenAccount.DisplayName();
            var avatar = LumenAccount.Avatar();
            Check(!string.IsNullOrEmpty(name), "Display name resolved");
            Check(avatar != null, "Avatar returned: " + (avatar != null ? (avatar.Width + "x" + avatar.Height) : "null"));

            // 5. Lumen window UI & menus (non-destructive)
            SeedLayout(root);
            Lumen.SuppressShellHooks = true;
            var app = new Application();
            var win = new Lumen();
            VerifyWatchdog(win);
            string tempPins = Path.Combine(root,"pins.xml");
            Check(win.file==tempPins && win.usagePath==Path.Combine(root,"usage.xml"),"Layout and usage isolated before construction");
            Check(win.Title == "START", "Window title is START");
            Check(win.brandText != null && win.brandText.Text == "START", "Top-left brand text is START");
            Check(win.brandIcon != null, "Top-left brand four-point star icon is attached");
            Check(LiquidTheme.CreateBrandStarIcon(20) != null, "LiquidTheme.CreateBrandStarIcon constructs cleanly");
            Check(LiquidTheme.LoadExeIcon() != null, "LiquidTheme.LoadExeIcon renders crisp star icon");
            string icoPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"source\Lumen.ico");
            byte[] icoBytes = File.Exists(icoPath) ? File.ReadAllBytes(icoPath) : new byte[0];
            Check(icoBytes.Length > 100 && icoBytes[0] == 0 && icoBytes[1] == 0 && icoBytes[2] == 1 && icoBytes[3] == 0,
                "source\\Lumen.ico exists with valid ICO header (" + icoBytes.Length + " bytes)");
            Check(win.topBar.ColumnDefinitions.Count == 3, "Top bar has 3 columns (image & close buttons removed)");
            Check(win.opacityControls.Visibility == Visibility.Collapsed, "Top opacity slider collapsed by default");
            Check(win.colOpacity.Width.Value == 0, "Top opacity column width is 0 by default");

            // Check pin / unpin context menu wording
            var samplePin = System.Xml.Linq.XDocument.Load(tempPins)
                .Root.Elements("i")
                .Select(x => new Tile((string)x.Attribute("g"), (string)x.Attribute("n"), (string)x.Attribute("t")))
                .First(t => t.Group != Lumen.RecentGroupKey && t.Group != Lumen.StandaloneGroupKey && t.Group != "图片" && !t.Group.StartsWith("图片:"));
            var leftPinned = new Tile("", samplePin.Name, samplePin.Target);
            Check(win.IsPinned(leftPinned), "Sample pinned app detected via IsPinned");
            var leftPinnedMenu = MenuLabels(win.BuildTileMenu(leftPinned));
            Check(leftPinnedMenu.Contains("从「开始」屏幕取消固定") && !leftPinnedMenu.Contains("固定到常用") && !leftPinnedMenu.Contains("固定到「开始」屏幕"),
                "Pinned left-list app shows Unpin instead of Pin: " + string.Join(", ", leftPinnedMenu));

            var leftUnpinned = new Tile("", "NonExistentApp", @"C:\__no_such_app__.exe");
            Check(!win.IsPinned(leftUnpinned), "Unpinned app detected correctly");
            var leftUnpinnedMenu = MenuLabels(win.BuildTileMenu(leftUnpinned));
            Check(leftUnpinnedMenu.Contains("固定到「开始」屏幕") && !leftUnpinnedMenu.Contains("固定到常用"),
                "Unpinned left-list app shows Pin to Start: " + string.Join(", ", leftUnpinnedMenu));

            var rightBoardMenu = MenuLabels(win.BuildTileMenu(samplePin));
            Check(rightBoardMenu.Contains("从「开始」屏幕取消固定") && !rightBoardMenu.Any(l => l.Contains("预览")),
                "Right-board pinned tile shows Unpin without preview wording: " + string.Join(", ", rightBoardMenu));

            // 5b. Diff-target pinned apps (shell:AppsFolder vs .lnk) & cross-group dedup
            string[] mustBePinned = new string[] { "飞书", "百度网盘", "Anytxt Searcher 1.3", "Godot_v4.6.1-stable_mono_win64" };
            foreach (var appName in mustBePinned)
            {
                var foundApp = win.apps.FirstOrDefault(a => a.Name.Equals(appName, StringComparison.OrdinalIgnoreCase));
                Check(foundApp != null, "Found app in apps.tsv: " + appName);
                Check(win.IsPinned(foundApp), "Fixture app detected as pinned: " + appName);
                var m = MenuLabels(win.BuildTileMenu(foundApp));
                Check(m.Contains("从「开始」屏幕取消固定") && !m.Contains("固定到「开始」屏幕"),
                    "Menu shows Unpin for fixture app: " + appName);
            }
            var obsidianApp = win.apps.FirstOrDefault(a => a.Name.Equals("Obsidian", StringComparison.OrdinalIgnoreCase));
            Check(obsidianApp != null && !win.IsPinned(obsidianApp), "Legacy 常用 item (Obsidian) is NOT treated as pinned");

            int pinsBefore = win.pins.Count;
            var feishuApp = win.apps.First(a => a.Name == "飞书");
            win.Add(feishuApp, Lumen.StandaloneGroupKey, null);
            Check(win.pins.Count == pinsBefore, "Adding already-pinned app (飞书) to standalone does NOT duplicate");
            win.Add(feishuApp, Lumen.RecentGroupKey, null);
            Check(win.pins.Count == pinsBefore, "Adding already-pinned app (飞书) to 常用/最近使用 does NOT duplicate");

            // 5b2. Recent group title, left list labels, strictly 5 MRU ordering
            Check(win.titles[Lumen.RecentGroupKey] == "最近使用", "Recent group title migrated to 最近使用");
            Check(((TextBlock)win.back.Child).Text.Contains("最近优先"), "Left list sort button shows 最近优先");

            var sixUnpinned = win.apps.Where(a => !win.IsPinned(a) && (!win.rank.ContainsKey(a) || win.rank[a] < 90)).Take(7).ToList();
            Check(sixUnpinned.Count == 7, "Found 7 unpinned apps for recent & standalone tests");
            for (int ri = 0; ri < 6; ri++)
            {
                win.Track(sixUnpinned[ri]);
            }
            var recent = win.RecentApps();
            Check(recent.Count == 5, "RecentApps capped strictly at 5: got " + recent.Count);
            Check(win.SameApp(recent[0], sixUnpinned[5]), "Most recently launched app (6th) is slot 0");
            Check(win.SameApp(recent[4], sixUnpinned[1]), "2nd launched app is slot 4 (1st evicted)");
            Check(!recent.Any(r => win.SameApp(r, sixUnpinned[0])), "1st launched app was evicted from top 5");
            Check(win.filtered.Any(r => r.App == null && r.Folder == null && r.Text == "最近使用"), "Left app list contains 最近使用 section");

            // 5b3. Standalone ungrouped pin, redirect from 常用, move to group & back, no dup
            var soloTarget = sixUnpinned[6];
            int countBeforeSolo = win.pins.Count;
            win.Add(soloTarget, Lumen.RecentGroupKey, null);
            Check(win.pins.Count == countBeforeSolo + 1, "Add targeting 常用 added 1 tile");
            var soloPin = win.pins.FirstOrDefault(p => win.SameApp(p, soloTarget));
            Check(soloPin != null && soloPin.Group == Lumen.StandaloneGroupKey, "Add targeting 常用 redirected to standalone area");
            Check(win.IsPinned(soloTarget), "Standalone tile counts as pinned");
            win.Add(soloTarget, Lumen.StandaloneGroupKey, null);
            Check(win.pins.Count == countBeforeSolo + 1, "Re-pinning standalone app does NOT duplicate");

            win.Add(soloPin, "办公", null);
            Check(soloPin.Group == "办公" && !win.pins.Any(p => p.Group == Lumen.StandaloneGroupKey && win.SameApp(p, soloTarget)),
                "Standalone tile moves cleanly into 办公 group");
            win.Add(soloPin, Lumen.StandaloneGroupKey, null);
            Check(soloPin.Group == Lumen.StandaloneGroupKey, "Grouped tile moves cleanly back to standalone area");
            win.pins.Remove(soloPin);

            // 5b4. Group block reorder across lanes
            int origToolsLane = Array.FindIndex(win.lanes, l => l.Contains("工具"));
            int origToolsIdx = origToolsLane >= 0 ? win.lanes[origToolsLane].IndexOf("工具") : -1;
            Check(origToolsLane >= 0 && origToolsIdx >= 0, "Located 工具 group in lanes");
            win.MoveGroup("工具", 2, 0);
            Check(win.lanes[2][0] == "工具" && !win.lanes[origToolsLane].Contains("工具"), "MoveGroup moved 工具 to lane 2 index 0");
            win.MoveGroup("工具", origToolsLane, origToolsIdx);
            Check(win.lanes[origToolsLane][origToolsIdx] == "工具", "MoveGroup restored 工具 to original slot");

            // 5b5. Group creation, deletion, migration to standalone, and LoadGroups persistence (on isolated temp pins.xml)
            var grpMenuArt = MenuLabels(win.BuildGroupMenu("Art"));
            Check(grpMenuArt.Contains("重命名分组") && grpMenuArt.Contains("新建分组") && grpMenuArt.Contains("删除分组"),
                "Group menu for Art contains rename, create, and delete: " + string.Join(", ", grpMenuArt));
            var grpMenuRecent = MenuLabels(win.BuildGroupMenu(Lumen.RecentGroupKey));
            Check(grpMenuRecent.Contains("新建分组") && !grpMenuRecent.Contains("删除分组"),
                "Group menu for 最近使用 contains create and excludes delete: " + string.Join(", ", grpMenuRecent));
            var boardMenu = MenuLabels(win.BuildBoardMenu(0));
            Check(boardMenu.Contains("新建分组") && boardMenu.Contains("添加图片组件…"),
                "Board context menu contains create group and add picture: " + string.Join(", ", boardMenu));

            string newGrpId = win.CreateGroup("测试新分组", 2, 5, null);
            Check(!string.IsNullOrEmpty(newGrpId) && win.lanes[2].Contains(newGrpId) && win.titles[newGrpId] == "测试新分组",
                "CreateGroup added 测试新分组 in lane 2");
            win.LoadGroups();
            Check(win.lanes[2].Contains(newGrpId) && win.titles[newGrpId] == "测试新分组",
                "Created group persisted across LoadGroups reload");

            Check(win.DeleteGroup(newGrpId, true), "DeleteGroup removed empty group");
            win.LoadGroups();
            Check(!win.lanes.SelectMany(l => l).Contains(newGrpId),
                "Deleted empty group stayed deleted across LoadGroups reload");

            string grpWithTileId = win.CreateGroup("待删除非空组", 1, 5, null);
            var migratedTile = new Tile(grpWithTileId, "MigratedTestApp", @"C:\__migrated_test__.exe");
            win.pins.Add(migratedTile);
            Check(win.DeleteGroup(grpWithTileId, true), "DeleteGroup removed non-empty group");
            Check(migratedTile.Group == Lumen.StandaloneGroupKey && win.pins.Contains(migratedTile),
                "Tile from deleted group moved to standalone area and preserved");
            win.LoadGroups();
            Check(!win.lanes.SelectMany(l => l).Contains(grpWithTileId) && win.pins.Contains(migratedTile) && migratedTile.Group == Lumen.StandaloneGroupKey,
                "Non-empty group deletion and standalone migration persisted across LoadGroups reload");
            win.pins.Remove(migratedTile);

            string defaultGrp = win.lanes.SelectMany(l => l).First(g => g != Lumen.RecentGroupKey && g != "图片" && !g.StartsWith("图片:") && !g.StartsWith("grp:"));
            Check(win.DeleteGroup(defaultGrp, true), "DeleteGroup removed default group " + defaultGrp + " on temp pins.xml");
            win.LoadGroups();
            Check(!win.lanes.SelectMany(l => l).Contains(defaultGrp),
                "Deleted default group " + defaultGrp + " stayed deleted across LoadGroups reload (no reset)");

            Check(!win.DeleteGroup(Lumen.RecentGroupKey, true), "DeleteGroup refuses to delete 最近使用");

            // 5b6. Dynamic VisibleCapacity follows resized card height (no hardcoded 10-item cap)
            string capGrpId = win.CreateGroup("高度容量测试", 2, 5, null);
            var capTiles = new System.Collections.Generic.List<Tile>();
            for (int ti = 0; ti < 13; ti++)
            {
                var ct = new Tile(capGrpId, "CapApp" + ti, @"C:\__cap_app_" + ti + "__.exe");
                capTiles.Add(ct);
                win.pins.Add(ct);
            }
            const System.Reflection.BindingFlags cardFlags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var cardMap = (System.Collections.Generic.IDictionary<string, Border>)typeof(Lumen).GetField("cards", cardFlags).GetValue(win);
            foreach (int rowCount in new[] { 1, 2 })
            {
                win.ResizeGroup(capGrpId, 1, rowCount);
                var savedCard = Lumen.ReadLayout(tempPins).Elements("group").Single(g => (string)g.Attribute("name") == capGrpId);
                Check((int)savedCard.Attribute("cols") == 1 && (int)savedCard.Attribute("rows") == rowCount,
                      "Persist compact group 1x" + rowCount);
                Check(win.VisibleCapacity(capGrpId) == rowCount && HasFoldArrow(cardMap[capGrpId]),
                      "Overflow shows fold arrow at 1x" + rowCount);
            }
            win.ResizeGroup(capGrpId, 5, 2);
            Check(win.VisibleCapacity(capGrpId) == 10, "VisibleCapacity at 5x2 is 10 (items > 10 fold): got " + win.VisibleCapacity(capGrpId));
            win.ResizeGroup(capGrpId, 5, 3);
            Check(!HasFoldArrow(cardMap[capGrpId]), "Hide fold arrow when all 13 items fit");
            Check(win.VisibleCapacity(capGrpId) == 15, "VisibleCapacity at 5x3 expands to 15 (all 13 fit, no fold): got " + win.VisibleCapacity(capGrpId));
            win.ResizeGroup(capGrpId, 5, 2);
            Check(win.VisibleCapacity(capGrpId) == 10, "VisibleCapacity back at 5x2 returns to 10: got " + win.VisibleCapacity(capGrpId));
            var stage = (Grid)typeof(Lumen).GetField("stage", cardFlags).GetValue(win);
            win.ResizeGroup(capGrpId, 2, 2);
            string neighbor = win.CreateGroup("Preview", 2, 2, capGrpId);
            Action arrangeBoard = delegate {
                stage.Measure(new Size(1080,634));
                stage.Arrange(new Rect(0,0,1080,634));
                stage.UpdateLayout();
            };
            arrangeBoard();
            foreach(int cols in new[]{3,4,1,2}){
                var preview = win.ResizePreview(neighbor,cols,1);
                win.ResizeGroup(neighbor,cols,1);
                arrangeBoard();
                var card = cardMap[neighbor];
                var actual = card.TranslatePoint(new Point(),stage);
                Check((actual-preview.TopLeft).Length < 2 && Math.Abs(card.ActualWidth-preview.Width)<1 &&
                      Math.Abs(card.ActualHeight-preview.Height)<1,"Preview matches resized card at "+cols+" columns "+preview+" actual "+actual+" "+card.RenderSize);
            }
            var widths = Enumerable.Range(1,5).Select(c=>win.ResizePreview(neighbor,c,1).Width).ToArray();
            Check(Lumen.NearestColumn(widths, widths[0]+78)==2, "Single to paired column snap uses actual widths");
            var type = typeof(Lumen);
            type.GetMethod("Guide",cardFlags).Invoke(win,new object[]{900d,550d,146d,383d,"3 x 9"});
            stage.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            Check(stage.DesiredSize.Height==634,"Offscreen guide does not scale the menu");
            type.GetMethod("ClearGuide",cardFlags).Invoke(win,null);
            win.ResizeGroup(capGrpId,1,1);
            win.LoadGroups();
            Check(win.VisibleCapacity(capGrpId)==1,"Reload single cell group");
            var toggleGroup = type.GetMethod("Toggle",cardFlags);
            var activeGroup = type.GetField("active",cardFlags);
            toggleGroup.Invoke(win,new object[]{capGrpId});
            Check((string)activeGroup.GetValue(win)==capGrpId,"Expand overflowing single cell group");
            toggleGroup.Invoke(win,new object[]{capGrpId});
            Check(activeGroup.GetValue(win)==null,"Collapse single cell group");
            type.GetMethod("StartGroupRename",cardFlags).Invoke(win,new object[]{capGrpId});
            arrangeBoard();
            var editor=(TextBox)type.GetField("editing",cardFlags).GetValue(win);
            Check(editor!=null && editor.ActualWidth>=30,"Single column rename editor has usable width");
            editor.RaiseEvent(new System.Windows.Input.KeyboardFocusChangedEventArgs(
                System.Windows.Input.Keyboard.PrimaryDevice,0,editor,null){RoutedEvent=System.Windows.Input.Keyboard.LostKeyboardFocusEvent});
            Check(type.GetField("editing",cardFlags).GetValue(win)==null && HasFoldArrow(cardMap[capGrpId]),"Finish compact group rename");
            win.DeleteGroup(neighbor,false);
            foreach (var ct in capTiles) win.pins.Remove(ct);
            win.DeleteGroup(capGrpId, false);

            // 5b7. Real-time system-wide foreground app resolution & tracking (isolated temp usage.xml)
            var resChrome = win.ResolveForegroundApp(@"C:\Program Files\Google\Chrome\Application\chrome.exe", "", "Google Chrome");
            Check(resChrome != null && resChrome.Name.IndexOf("Chrome", StringComparison.OrdinalIgnoreCase) >= 0,
                "ResolveForegroundApp matched Chrome: " + (resChrome != null ? resChrome.Name : "null"));

            var resGemini = win.ResolveForegroundApp(@"C:\Users\Example\AppData\Local\Google\Gemini\app-1.29.3\Gemini.exe", "", "Gemini");
            Check(resGemini != null && resGemini.Name.IndexOf("Gemini", StringComparison.OrdinalIgnoreCase) >= 0,
                "ResolveForegroundApp matched Electron versioned Gemini: " + (resGemini != null ? resGemini.Name : "null"));

            var resTerm = win.ResolveForegroundApp(@"C:\Program Files\WindowsApps\Microsoft.WindowsTerminal_1.25.3131.0_x64__8wekyb3d8bbwe\WindowsTerminal.exe", "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", "Terminal");
            Check(resTerm != null && resTerm.Target.IndexOf("Microsoft.WindowsTerminal", StringComparison.OrdinalIgnoreCase) >= 0,
                "ResolveForegroundApp matched UWP Windows Terminal AUMID: " + (resTerm != null ? resTerm.Target : "null"));

            var resExp = win.ResolveForegroundApp(@"C:\Windows\explorer.exe", "Microsoft.Windows.Explorer", "文档 - 文件资源管理器");
            Check(resExp != null && (resExp.Name.Contains("资源管理器") || resExp.Target.IndexOf("Microsoft.Windows.Explorer", StringComparison.OrdinalIgnoreCase) >= 0),
                "ResolveForegroundApp matched File Explorer: " + (resExp != null ? resExp.Name : "null"));

            var resWuWa = win.ResolveForegroundApp(@"C:\TestGames\Waves\launcher.exe", "", "鸣潮");
            Check(resWuWa != null && resWuWa.Name.Contains("鸣潮") && !resWuWa.Name.Contains("莉莉丝"),
                "ResolveForegroundApp isolated generic launcher.exe to 鸣潮 (not 莉莉丝启动器): " + (resWuWa != null ? resWuWa.Name : "null"));

            bool tracked1 = win.TrackForeground(@"C:\Program Files\Google\Chrome\Application\chrome.exe", "", "Chrome", false);
            Check(tracked1 && win.RecentApps()[0].Name.IndexOf("Chrome", StringComparison.OrdinalIgnoreCase) >= 0,
                "TrackForeground moved Chrome to RecentApps slot 0");
            bool trackedDup = win.TrackForeground(@"C:\Program Files\Google\Chrome\Application\chrome.exe", "", "Chrome", false);
            Check(!trackedDup, "TrackForeground is a no-op when app is already at slot 0");
            bool tracked2 = win.TrackForeground(@"C:\Windows\explorer.exe", "Microsoft.Windows.Explorer", "Explorer", false);
            Check(tracked2 && win.SameApp(win.RecentApps()[0], resExp) && win.SameApp(win.RecentApps()[1], resChrome),
                "TrackForeground shifted Explorer to slot 0 and Chrome to slot 1");

            var resSteam = win.ResolveForegroundApp(@"C:\TestGames\Steam\bin\cef\cef.win64\steamwebhelper.exe", "", "Steam");
            Check(resSteam != null && resSteam.Name.IndexOf("Steam", StringComparison.OrdinalIgnoreCase) >= 0 && resSteam.Name.IndexOf("WebHelper", StringComparison.OrdinalIgnoreCase) < 0,
                "ResolveForegroundApp mapped steamwebhelper.exe to Steam: " + (resSteam != null ? resSteam.Name : "null"));

            string scanTempDir = Path.Combine(tempDir, "scan_test");
            int scanCount = LumenAppScanner.ScanToFiles(scanTempDir, false);
            Check(scanCount > 20 && File.Exists(Path.Combine(scanTempDir, "apps.tsv")) && File.Exists(Path.Combine(scanTempDir, "catalog.tsv")),
                "LumenAppScanner.ScanToFiles discovered " + scanCount + " apps and wrote apps.tsv/catalog.tsv");
            var scannedApps = File.ReadLines(Path.Combine(scanTempDir, "apps.tsv"))
                .Select(l => l.Split('\t')).Where(p => p.Length >= 2)
                .Select(p => new Tile("", p[0], p[1])).ToList();
            LumenAppScanner.CreateDefaultPinsIfMissing(scanTempDir, scannedApps);
            string genPinsPath = Path.Combine(scanTempDir, "pins.xml");
            Check(File.Exists(genPinsPath), "CreateDefaultPinsIfMissing created pins.xml");
            string genPinsTxt = File.ReadAllText(genPinsPath, System.Text.Encoding.UTF8);
            Check(genPinsTxt.Contains("最近使用") && genPinsTxt.Contains("<i ") && !genPinsTxt.Contains(@"E:\Pictures"),
                "Generated pins.xml contains 最近使用, imported items, and zero hardcoded pictures");

            string customData = Lumen.ResolveDataRoot(new string[] { "--data-dir=" + scanTempDir });
            Check(customData == scanTempDir, "ResolveDataRoot respects --data-dir");
            Check(Lumen.ResolveDataRoot(args)==root, "Process data directory matches isolated fixture");

            var openWins = LumenUsageTracker.EnumerateOpenWindowsInZOrder((uint)System.Diagnostics.Process.GetCurrentProcess().Id, 10);
            Check(openWins != null && openWins.Count > 0, "EnumerateOpenWindowsInZOrder found real open windows: " + (openWins != null ? openWins.Count : 0));

            using (var ut = new LumenUsageTracker(win.Dispatcher, delegate(ForegroundAppInfo info) { }))
            {
                Check(ut.IsHookActive, "LumenUsageTracker SetWinEventHook installed");
            }
            var utDisposed = new LumenUsageTracker(win.Dispatcher, delegate(ForegroundAppInfo info) { });
            Check(utDisposed.IsHookActive, "LumenUsageTracker second instance hook active");
            utDisposed.Dispose();
            Check(!utDisposed.IsHookActive, "LumenUsageTracker cleanly unhooked on Dispose");

            // Distinct similar-named apps must NOT collide
            var pMingchao = win.pins.First(p => p.Name == "鸣潮");
            var pLilith = win.pins.First(p => p.Name == "莉莉丝启动器");
            Check(!win.SameApp(pMingchao, pLilith), "Distinct apps (鸣潮 vs 莉莉丝启动器) do NOT collide");
            var pVs = win.pins.First(p => p.Name == "Visual Studio");
            var pVsCode = win.pins.First(p => p.Name == "Visual Studio Code");
            Check(!win.SameApp(pVs, pVsCode), "Distinct apps (Visual Studio vs VS Code) do NOT collide");
            var pCv = win.pins.First(p => p.Name == "Clash Verge");
            var pCfw = win.pins.First(p => p.Name == "Clash for Windows");
            Check(!win.SameApp(pCv, pCfw), "Distinct apps (Clash Verge vs Clash for Windows) do NOT collide");

            // 5c. CloudStore pin sync parser & deterministic delta apply/remove in temp dir
            var data = System.Text.Encoding.Unicode.GetBytes("W~A.test\u14caW~B.test\u14caW~A.test\u14ca");
            var cloudIds=LumenCloudSync.ParseTileIds(data);
            Check(cloudIds.SequenceEqual(new[]{"A.test","B.test"}),"Cloud IDs parsed in order without duplicates");

            string syntheticFolder = Path.Combine(tempDir, "__LumenSyntheticCloudSyncTest__");
            Directory.CreateDirectory(syntheticFolder);
            var syntheticWithFolder = cloudIds.ToList();
            if (!syntheticWithFolder.Any(id => id.Equals(syntheticFolder, StringComparison.OrdinalIgnoreCase)))
                syntheticWithFolder.Add(syntheticFolder);

            string syncTemp = Path.Combine(tempDir, "cloudsync_test");
            Directory.CreateDirectory(syncTemp);
            // Seed baseline snapshot just like outputs\Lumen\cloudsync.txt so we test incremental delta
            LumenCloudSync.SaveSyncedSnapshot(syncTemp, cloudIds);
            int beforeSync = win.pins.Count;
            string snapshot = Path.Combine(syncTemp, "cloudsync.txt");
            string priorLayout = File.ReadAllText(tempPins);
            using (File.Open(snapshot, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Check(!win.ApplyCloudSyncDelta(syntheticWithFolder, syncTemp), "Locked snapshot defers sync");
                Check(win.pins.Count == beforeSync && File.ReadAllText(tempPins) == priorLayout,
                    "Locked snapshot preserves memory and disk layout");
            }
            bool syncChanged1;
            using (File.Open(snapshot, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                syncChanged1 = win.ApplyCloudSyncDelta(syntheticWithFolder, syncTemp);
                var token = (string)Lumen.ReadLayout(tempPins).Attribute("cloudSync");
                Check(File.Exists(Path.Combine(syncTemp, token + ".pending")), "Layout records blocked snapshot for restart");
            }
            Check(!win.ApplyCloudSyncDelta(syntheticWithFolder, syncTemp) && !Directory.GetFiles(syncTemp, "*.pending").Any(),
                "Retry completes snapshot without applying the delta twice");
            Check(syncChanged1, "Initial CloudSync delta applied");
            Check(win.pins.Any(p => p.Group == Lumen.StandaloneGroupKey && p.Target.Equals(syntheticFolder, StringComparison.OrdinalIgnoreCase)),
                "Synthetic folder synced into standalone area (NOT 常用)");
            Check(win.pins.Count == beforeSync + 1, "Incremental CloudSync added only 1 new item (no duplicates of existing pins), delta=" + (win.pins.Count - beforeSync));

            var withoutSynthetic = syntheticWithFolder.Where(id => !id.Equals(syntheticFolder, StringComparison.OrdinalIgnoreCase)).ToList();
            bool syncChanged2 = win.ApplyCloudSyncDelta(withoutSynthetic, syncTemp);
            Check(syncChanged2, "Removal CloudSync delta applied");
            Check(!win.pins.Any(p => p.Target.Equals(syntheticFolder, StringComparison.OrdinalIgnoreCase)),
                "Synthetic folder removed cleanly when unpinned from Windows Start");

            win.ApplyCloudSyncDelta(syntheticWithFolder,syncTemp);
            var imported=win.pins.Single(p=>p.Target.Equals(syntheticFolder,StringComparison.OrdinalIgnoreCase));
            Check(imported.ImportedId==syntheticFolder,"source id recorded");
            Check(File.ReadAllText(tempPins).Contains("importedId="),"source id persisted");
            win.Add(imported,"Art",null);
            Check(imported.Group=="Art"&&imported.ImportedId==null,"manual move clears origin");
            win.ApplyCloudSyncDelta(withoutSynthetic,syncTemp);
            Check(win.pins.Contains(imported),"manual group survives remote removal");
            var oldPins=win.pins.ToArray();
            win.ApplyCloudSyncDelta(withoutSynthetic.Take(1).ToList(),syncTemp);
            Check(oldPins.All(x=>win.pins.Contains(x)),"partial remote snapshot preserves manual pins");
            win.ApplyCloudSyncDelta(new System.Collections.Generic.List<string>(),syncTemp);
            Check(oldPins.All(x=>win.pins.Contains(x)),"empty snapshot preserves manual pins");
            // 5d. Taskbar dynamic glass INI generation & maximized detection
            string sampleExisting = "[Mod]\r\nLibraryFileName=windows-11-taskbar-styler_1.11.2_716325.dll\r\nDisabled=0\r\nInclude=explorer.exe\r\nArchitecture=x86-64\r\nVersion=1.11.2\r\nSettingsChangeTime=100\r\n";
            string iniDesktop = LumenTaskbarGlass.BuildTaskbarIniContent(sampleExisting, false, 200);
            Check(iniDesktop.Contains("LibraryFileName=windows-11-taskbar-styler_1.11.2_716325.dll") && iniDesktop.Contains("SettingsChangeTime=200"),
                "Taskbar INI preserves [Mod] header and updates SettingsChangeTime");
            Check(iniDesktop.Contains("Fill:=<SolidColorBrush Color=\"Transparent\"/>") && iniDesktop.Contains("Visibility=Collapsed") && iniDesktop.Contains("Border#OverflowFlyoutBackgroundBorder"),
                "Desktop taskbar INI is pure transparent, no stroke, liquid-glass tray overflow");

            string iniMax = LumenTaskbarGlass.BuildTaskbarIniContent(sampleExisting, true, 201);
            Check(iniMax.Contains("TintOpacity=\"0.28\"") && iniMax.Contains("Visibility=Visible") && iniMax.Contains("Border#OverflowFlyoutBackgroundBorder"),
                "Maximized taskbar INI uses frosted liquid-glass blur, visible stroke, liquid-glass tray overflow");
            string iniPriOnly = LumenTaskbarGlass.BuildTaskbarIniContent(sampleExisting, true, false, 202);
            Check(iniPriOnly.Contains("Fill:={{isPrimaryMonitor?`" + LumenTaskbarGlass.GlassBg + "`:`" + LumenTaskbarGlass.TransparentBrush + "`}}") &&
                  iniPriOnly.Contains("Visibility={{isPrimaryMonitor?`Visible`:`Collapsed`}}") &&
                  !iniPriOnly.Contains("primaryTrayW"),
                "Per-monitor (primary=true, secondary=false) emits primary glass / secondary transparent via isPrimaryMonitor");

            string iniSecOnly = LumenTaskbarGlass.BuildTaskbarIniContent(sampleExisting, false, true, 203);
            Check(iniSecOnly.Contains("Fill:={{isPrimaryMonitor?`" + LumenTaskbarGlass.TransparentBrush + "`:`" + LumenTaskbarGlass.GlassBg + "`}}") &&
                  iniSecOnly.Contains("Visibility={{isPrimaryMonitor?`Collapsed`:`Visible`}}") &&
                  !iniSecOnly.Contains("primaryTrayW"),
                "Per-monitor (primary=false, secondary=true) emits primary transparent / secondary glass via isPrimaryMonitor");

            bool livePriMax, liveSecMax;
            LumenTaskbarGlass.GetMonitorMaximizedStates(out livePriMax, out liveSecMax);
            Console.WriteLine("Window state sample: primary=" + livePriMax + ", secondary=" + liveSecMax);
            Check(iniDesktop.Contains("Border#HoverFlyoutBackground") &&
                  iniDesktop.Contains("Border#VirtualDesktopSwitcherBackground") &&
                  iniDesktop.Contains("Border#VirtualDesktopBarBackground") &&
                  iniDesktop.Contains("ContentPresenter#LayoutRoot") &&
                  iniDesktop.Contains("VirtualDesktopBarBackgroundAcrylicBrushThemed") &&
                  iniDesktop.Contains("VirtualDesktopBarBackgroundBrushThemed") &&
                  iniDesktop.Contains("VirtualDesktopElementThemed") &&
                  iniDesktop.Contains("TextBlock#VirtualDesktopNameBlock") &&
                  iniDesktop.Contains("DynamicFlowPanel#DFCPanel") &&
                  iniDesktop.Contains("SwitchItemThumbnailButton#ThumbnailHost") &&
                  iniDesktop.Contains("AltTab") &&
                  iniDesktop.Contains("TaskViewTimelineItemTitleBackgroundBrush"),
                "Taskbar INI emits hover flyout, Task View cards, Alt+Tab, resource variables, and tooltip glass rules");

            string iniNotif = LumenTaskbarGlass.BuildNotificationIniContent("[Mod]\r\nLibraryFileName=windows-11-notification-center-styler_1.8_716325.dll\r\nInclude=ShellExperienceHost.exe|ShellHost.exe\r\n", 202);
            Check(iniNotif.Contains("TintOpacity=\"0.30\"") && iniNotif.Contains("Grid#CalendarCenterGrid") && iniNotif.Contains("Grid#NotificationCenterGrid") && iniNotif.Contains("Grid#ControlCenterRegion"),
                "Notification/Calendar/ControlCenter INI rules preserved with TintOpacity=0.30");
            Check(iniNotif.Contains("Include=ShellExperienceHost.exe|ShellHost.exe|SearchHost.exe"),
                "Notification mod [Mod] Include adds SearchHost.exe");
            Check(iniNotif.Contains("Cortana.UI.Views.TaskbarSearchPage > * > Border#AppBorder") &&
                  iniNotif.Contains("Border#AccentAppBorder") &&
                  iniNotif.Contains("Border#LayerBorder") &&
                  iniNotif.Contains("Border#AccentLayerBorder") &&
                  iniNotif.Contains("Border#dropshadow") &&
                  iniNotif.Contains("Border#TaskbarSearchBackground") &&
                  iniNotif.Contains("Cortana.UI.Views.RichSearchBoxControl#SearchBoxControl") &&
                  iniNotif.Contains("RequestedTheme=2") &&
                  iniNotif.Contains("TintOpacity=\"0.38\"") &&
                  iniNotif.Contains("themeResourceVariables[0]=SearchBoxTextControlBackground") &&
                  iniNotif.Contains("themeResourceVariables[16]=PlaceHolderForegroundBrush"),
                "Notification mod emits SearchHost TaskbarSearchPage, RichSearchBoxControl, and themeResourceVariables rules");
            string custom = "[Mod]\r\nDisabled=0\r\n[Settings]\r\ncontrolStyles[0].target=CustomPanel\r\ncontrolStyles[0].styles[0]=Opacity=0.4\r\n";
            Check(LumenTaskbarGlass.BuildNotificationIniContent(custom, 204)==custom &&
                  LumenTaskbarGlass.BuildTaskbarIniContent(custom, true, 204)==custom,
                  "Foreign Windhawk styles survive refresh");
            string customized = iniDesktop.TrimEnd()+"\r\n[Custom]\r\nUserValue=42\r\n";
            string updated = LumenTaskbarGlass.BuildTaskbarIniContent(customized,true,205);
            Check(updated.Contains("UserValue=42") && updated!=customized &&
                  LumenTaskbarGlass.BuildTaskbarIniContent(updated,true,206)==updated,
                  "Dynamic rules preserve custom sections and avoid redundant writes");
            string iniNotif2 = LumenTaskbarGlass.BuildNotificationIniContent(iniNotif, 203);
            Check(iniNotif2.Contains("Include=ShellExperienceHost.exe|ShellHost.exe|SearchHost.exe") && !iniNotif2.Contains("SearchHost.exe|SearchHost.exe"),
                "BuildNotificationIniContent Include update is idempotent");

            string engineSample = "[Settings]\r\nLoggingVerbosity=0\r\nInclude=explorer.exe|ShellExperienceHost.exe|ShellHost.exe\r\nExclude=*\r\n";
            string engineNext = LumenTaskbarGlass.EnsureEngineInclude(engineSample, "SearchHost.exe");
            Check(engineNext.Contains("Include=explorer.exe|ShellExperienceHost.exe|ShellHost.exe|SearchHost.exe") && engineNext.Contains("Exclude=*"),
                "EnsureEngineInclude appends SearchHost.exe and preserves other keys");
            string engineNext2 = LumenTaskbarGlass.EnsureEngineInclude(engineNext, "SearchHost.exe");
            Check(engineNext2 == engineNext, "EnsureEngineInclude is idempotent");

            // 5e. Windhawk root resolution (disabled, standard edition, custom portable, bundled portable)
            {
                string whStage = Directory.CreateDirectory(Path.Combine(tempDir, "wh-resolve")).FullName;
                string whMarker = Path.Combine(whStage, "windhawk-path.txt");
                string whEngine;

                File.WriteAllText(whMarker, "disabled");
                Check(LumenTaskbarGlass.ResolveWindhawkRoot(whStage, out whEngine) == null && whEngine == null,
                    "ResolveWindhawkRoot disables integration when windhawk-path.txt is disabled");

                string whStd = Directory.CreateDirectory(Path.Combine(whStage, "Path With Spaces")).FullName;
                File.WriteAllBytes(Path.Combine(whStd, "windhawk.exe"), new byte[0]);
                File.WriteAllText(Path.Combine(whStd, "windhawk.ini"), "[Storage]\r\nPortable=0\r\nAppDataPath=CustomData\r\n", System.Text.Encoding.Unicode);
                File.WriteAllText(whMarker, whStd, new System.Text.UTF8Encoding(true));
                Check(LumenTaskbarGlass.ResolveWindhawkRoot(whStage, out whEngine) == whStd && whEngine == null,
                    "ResolveWindhawkRoot reuses standard edition without writing portable INIs");

                File.WriteAllText(Path.Combine(whStd, "windhawk.ini"), "[Storage]\r\nPortable=1\r\nAppDataPath=CustomData\r\nEnginePath=Eng\\1.7.3\r\n", System.Text.Encoding.Unicode);
                string engDir = Directory.CreateDirectory(Path.Combine(whStd, @"Eng\1.7.3")).FullName;
                File.WriteAllText(Path.Combine(engDir, "engine.ini"), "[Storage]\r\nPortable=1\r\nAppDataPath=..\\..\\CustomData\\EngineAlt\r\n", System.Text.Encoding.Unicode);
                string expectedEng = Path.GetFullPath(Path.Combine(engDir, @"..\..\CustomData\EngineAlt"));
                Check(LumenTaskbarGlass.ResolveWindhawkRoot(whStage, out whEngine) == whStd && string.Equals(whEngine, expectedEng, StringComparison.OrdinalIgnoreCase),
                    "ResolveWindhawkRoot resolves custom portable AppDataPath and EnginePath");

                File.Delete(whMarker);
                string whBundled = Directory.CreateDirectory(Path.Combine(whStage, "Windhawk")).FullName;
                File.WriteAllBytes(Path.Combine(whBundled, "windhawk.exe"), new byte[0]);
                File.WriteAllText(Path.Combine(whBundled, "windhawk.ini"), "[Storage]\r\nPortable=1\r\nAppDataPath=AppData\r\n", System.Text.Encoding.Unicode);
                string expectedBundledEng = Path.GetFullPath(Path.Combine(whBundled, @"AppData\Engine"));
                Check(LumenTaskbarGlass.ResolveWindhawkRoot(whStage, out whEngine) == whBundled && string.Equals(whEngine, expectedBundledEng, StringComparison.OrdinalIgnoreCase),
                    "ResolveWindhawkRoot resolves bundled portable Windhawk directory");
            }

            bool maxProbe = LumenTaskbarGlass.HasMaximizedWindowOnPrimaryMonitor();
            Console.WriteLine("Primary maximized sample: " + maxProbe);

            // Check user profile button has NO redundant tooltip
            Check(win.userButton != null && win.userButton.ToolTip == null, "User profile button has no tooltip");

            // Check gear button tooltip bound to Windows Settings and placed ABOVE target
            var gearTip = win.gearButton != null ? win.gearButton.ToolTip as ToolTip : null;
            Check(gearTip != null && (string)gearTip.Content == "设置", "Gear button tooltip is 设置");
            Check(gearTip.Placement == System.Windows.Controls.Primitives.PlacementMode.Custom && gearTip.CustomPopupPlacementCallback != null,
                "Tooltip uses Custom placement callback");
            var placed = gearTip.CustomPopupPlacementCallback(new Size(60, 26), new Size(42, 42), new Point(0, 0));
            Check(placed != null && placed.Length > 0 && placed[0].Point.Y < 0,
                "Tooltip primary placement is above target (Y=" + placed[0].Point.Y + ")");
            Check(gearTip.Template != null, "Tooltip template is assigned");
            var sampleMenu = win.BuildTileMenu(samplePin);
            Check(sampleMenu.Template != null, "GlassMenu template is assigned");

            // Check taskbar right-click menu items
            var tbLabels = MenuLabels(win.BuildTaskbarMenu());
            Check(tbLabels.Contains("层叠窗口(D)") && tbLabels.Contains("堆叠显示窗口(E)") && tbLabels.Contains("并排显示窗口(I)") && tbLabels.Contains("显示桌面(S)") && tbLabels.Contains("任务管理器(K)") && tbLabels.Contains("START 属性") && tbLabels.Contains("任务栏设置(T)"),
                "Taskbar right-click menu contains expected items: " + string.Join(", ", tbLabels));
            if (LumenTaskbarActions.HasExplorerPatcher())
                Check(tbLabels.Contains("ExplorerPatcher 属性"), "ExplorerPatcher 属性 included when EP installed");

            // Check Account Menu items
            var acctLabels = MenuLabels(win.BuildAccountMenu());
            Check(acctLabels.Contains("更改账户设置") && acctLabels.Contains("管理 Microsoft 账户") && acctLabels.Contains("登录选项") && acctLabels.Contains("锁定") && acctLabels.Contains("注销"),
                "Account menu contains expected items: " + string.Join(", ", acctLabels));

            // Check Power Menu items (default: Sleep, Lock, SignOut, ShutDown, Restart, Settings; no Hibernate)
            var pwrDefault = MenuLabels(win.BuildPowerMenu());
            Check(pwrDefault.Contains("睡眠") && !pwrDefault.Contains("休眠") && pwrDefault.Contains("锁定") && pwrDefault.Contains("注销") && pwrDefault.Contains("关机") && pwrDefault.Contains("重启") && pwrDefault.Contains("电源和电池设置"),
                "Default Power menu items correct: " + string.Join(", ", pwrDefault));

            // Toggle Hibernate on, Sleep/Lock/SignOut off
            var photo=new Grid();var originalPhoto=new FramedImage{X=.3,Y=.6,Zoom=2};photo.Children.Add(originalPhoto);
            bool oldGlint=win.settings.DynamicGlint;int oldStrength=win.settings.GlassHighlight;
            win.settings.DynamicGlint=false;win.AttachPhotoLight(photo);Check(photo.Children.Count==1,"Photo off adds no layer");
            win.settings.DynamicGlint=true;win.AttachPhotoLight(photo);
            var lightLayer=(Border)photo.Children[1];var glow=(System.Windows.Media.LinearGradientBrush)lightLayer.Background;
            Check(!lightLayer.IsHitTestVisible && lightLayer.Opacity==0 && photo.Children[0]==originalPhoto && originalPhoto.Zoom==2,"Photo preserves input and crop");
            win.settings.GlassHighlight=0;win.ApplyAppearance();Check(glow.GradientStops.All(stop=>stop.Color.A==0) && ((System.Windows.Media.RadialGradientBrush)lightLayer.BorderBrush).GradientStops[0].Color.A==0,"Photo zero highlight");
            win.settings.GlassHighlight=200;win.ApplyAppearance();Check(glow.GradientStops[2].Color.A==96,"Photo live intensity");
            Lumen.PlaceSheen(lightLayer,new Point(15,30),240,160);double leftX=glow.StartPoint.X;
            Lumen.PlaceSheen(lightLayer,new Point(220,130),240,160);
            Check(glow.StartPoint.X>leftX && glow.EndPoint.Y>glow.StartPoint.Y && ((System.Windows.Media.RadialGradientBrush)lightLayer.BorderBrush).Center.X==220,"Diagonal sheen and edge tracking");
            win.settings.DynamicGlint=oldGlint;win.settings.GlassHighlight=oldStrength;win.ApplyAppearance();
            win.settings.ShowHibernate = true;
            win.settings.ShowSleep = false;
            win.settings.ShowLock = false;
            win.settings.ShowSignOut = false;
            var pwrCustom = MenuLabels(win.BuildPowerMenu());
            Check(pwrCustom.Contains("休眠") && !pwrCustom.Contains("睡眠") && !pwrCustom.Contains("锁定") && !pwrCustom.Contains("注销") && pwrCustom.Contains("关机") && pwrCustom.Contains("重启"),
                "Custom Power menu items correct: " + string.Join(", ", pwrCustom));

            // Toggle ShowTopOpacity / ShowFooterHints live
            win.settings.ShowTopOpacity = true;
            win.settings.ShowFooterHints = true;
            win.ApplyAppearance();
            Check(win.opacityControls.Visibility == Visibility.Visible && win.colOpacity.Width.Value == 182, "ShowTopOpacity=true reveals slider");
            win.settings.ShowTopOpacity = false;
            win.settings.ShowFooterHints = false;
            win.ApplyAppearance();
            Check(win.opacityControls.Visibility == Visibility.Collapsed && win.colOpacity.Width.Value == 0, "ShowTopOpacity=false hides slider again");

            // Check shared LiquidTheme glass slider style
            var sliderStyle = LiquidTheme.GlassSliderStyle();
            Check(sliderStyle != null && sliderStyle.TargetType == typeof(Slider), "LiquidTheme.GlassSliderStyle parses cleanly");
            Check(win.opacitySlider.Style == sliderStyle, "Lumen.opacitySlider uses GlassSliderStyle");

            // 6. PropertiesWindow constructs & switches all 4 categories
            var props = new PropertiesWindow(new LumenSettings(), tempDir, delegate { }, delegate { }, delegate { return "ok"; });
            for (int c = 0; c < 4; c++)
            {
                props.SelectCategory(c);
                Check(props.ActiveCategory == c, "PropertiesWindow switched to category " + c);
            }
            props.SelectCategory(1);
            var testCfg=new LumenSettings();
            var surf=Lumen.NewSurface();var edg=Lumen.NewEdge();
            Lumen.Tune(testCfg,edg,surf);
            Check(surf.GradientStops[0].Color.A==38 && edg.GradientStops[0].Color.A==219 && !testCfg.DynamicGlint,"Glass defaults unchanged");
            Check(Lumen.GlassColor(testCfg)==System.Windows.Media.Color.FromRgb(24,36,56),"Old glass default");
            testCfg.GlassBase=LumenSettings.ParseBase("a01d4b");
            Check(Lumen.GlassColor(testCfg)==System.Windows.Media.Color.FromRgb(160,29,75) && LumenSettings.ParseBase("#zz0000")==null,"Custom color input");
            testCfg.GlassBase="#C0C0C0";GlassInk.Apply(testCfg);
            var ink=GlassInk.For(LiquidTheme.White);
            Check(ink.Color.R<32 && GlassInk.For(LiquidTheme.Muted).Color.R<50 && GlassInk.For(LiquidTheme.Accent).Color.B<100,"Silver uses dark captions");
            testCfg.TextMode="Light";GlassInk.Apply(testCfg);Check(ink.Color.R>240,"Live light override");
            testCfg.GlassBase="#A01D4B";testCfg.TextMode="Dark";GlassInk.Apply(testCfg);Check(ink.Color.R<32,"Live dark override");
            testCfg.GlassTone=-70;testCfg.GlassHighlight=0;testCfg.GlassRim=200;testCfg.GlassTile=150;testCfg.DynamicGlint=true;testCfg.KeepMenuOpen=true;
            testCfg.Save(tempDir);
            var readCfg=LumenSettings.Load(tempDir);
            Lumen.FollowLight(new System.Windows.Controls.Border{Background=surf},surf,true);
            Lumen.Tune(readCfg,edg,surf);
            Check(readCfg.TextMode=="Dark" && readCfg.GlassBase=="#A01D4B" && readCfg.KeepMenuOpen && readCfg.DynamicGlint && readCfg.GlassTone==-70 && surf.GradientStops[0].Color.A==0 && edg.GradientStops[0].Color.A==255 && surf.GradientStops[3].Color.A==36,"Glass saved and applied");
            props.Close();

            int covered;
            bool hitTests=LumenShellIntegration.CheckStartButtonHits(out covered);
            if (!hitTests || covered==0) Check(hitTests,"Start button center hit tests on all monitors");
            else Console.WriteLine("SKIP: Covered Start buttons: "+covered);
            Console.WriteLine("NO_SECOND_LIVE_HOOKS");
            // 8. VSync staggered open/close animation & mid-flight reversal execute cleanly
            win.ShowStartWindow(null);
            Check(!LumenShellIntegration.IsNativeStartWindow(new WindowInteropHelper(win).Handle),
                  "START cannot be mistaken for Windows Start");
            var wasResident=win.settings.ResidentInTray;
            win.settings.ResidentInTray=false;
            win.YieldToNativeStart();
            Check(win.IsVisible && !win.exiting,"Native menu does not terminate standalone START");
            var wasHeld=win.settings.KeepMenuOpen;
            win.settings.ResidentInTray=true;
            win.settings.KeepMenuOpen=true;
            win.YieldToNativeStart();
            Check(!win.IsVisible,"Native foreground immediately hides even a pinned START during animation");
            win.YieldToNativeStart();
            win.settings.KeepMenuOpen=wasHeld;
            win.settings.ResidentInTray=wasResident;
            win.ShowStartWindow(null);
            Check(win.IsVisible,"START can reopen after yielding");
            var secondary=System.Windows.Forms.Screen.AllScreens.FirstOrDefault(screen=>!screen.Primary);
            if(secondary!=null)
                Check(System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(win).Handle).DeviceName==secondary.DeviceName &&
                      !win.ShowActivated && !win.Topmost,"Test launcher on secondary display without activation");
            var menuDpi=System.Windows.Media.VisualTreeHelper.GetDpi(win);
            Console.WriteLine("Menu DPI " + menuDpi.PixelsPerInchX + " left " + win.Left + " top " + win.Top);
            var area=System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(win).Handle).WorkingArea;
            Check(win.Left*menuDpi.DpiScaleX>=area.Left-1 && (win.Left+win.Width)*menuDpi.DpiScaleX<=area.Right+1,
                  "Menu fits destination monitor at its current DPI");
            Check(win.LastStaggerCount >= 20, "Staggered open items prepared (incl. left rows): " + win.LastStaggerCount);
            win.HideStartWindow(false);
            win.ShowStartWindow(null);
            win.settings.KeepMenuOpen=false;
            win.settings.HideOnDeactivate=true;
            win.settings.ResidentInTray=true;
            win.holdOpenCount++;
            win.OnOutsideClick();
            win.holdOpenCount--;
            var hiding = typeof(Lumen).GetField("isHiding", System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
            Check(!(bool)hiding.GetValue(win),"Modal interaction keeps menu open");
            var popup=(ContextMenu)typeof(Lumen).GetMethod("GlassMenu",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Invoke(win,null);
            popup.Items.Add(new MenuItem{Header="Example"});
            popup.StaysOpen=true;
            popup.Focusable=false;
            popup.IsHitTestVisible=false;
            popup.PlacementTarget=win;
            popup.Placement=System.Windows.Controls.Primitives.PlacementMode.Center;
            popup.IsOpen=true;
            Check(popup.IsOpen,"Popup opened before outside click");
            win.OnOutsideClick();
            Check(!popup.IsOpen && (bool)hiding.GetValue(win),"Outside click dismisses popup and launcher together");
            win.ShowStartWindow(null);
            var frame = new System.Windows.Threading.DispatcherFrame();
            var timeout = new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(430) };
            timeout.Tick+=delegate{timeout.Stop();frame.Continue=false;};
            win.settings.KeepMenuOpen=true;
            timeout.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            Check(win.IsVisible, "Reopening cancels the previous close deadline");
            win.settings.KeepMenuOpen=false;
            win.OnOutsideClick();
            frame=new System.Windows.Threading.DispatcherFrame();
            timeout.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            Check(!win.IsVisible, "Outside click completes hide within deadline");
            win.ShowStartWindow(null);
            win.settings.KeepMenuOpen=true;
            win.OnOutsideClick();
            Check(win.IsVisible && !(bool)typeof(Lumen).GetField("isHiding",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).GetValue(win),"Held menu ignores outside click");
            win.HideStartWindow(true);
            Check(!win.IsVisible, "ShowStartWindow/HideStartWindow animations & mid-flight reversals executed cleanly");
            

            {
                string pathForRecovery = Path.Combine(tempDir, "layoutRecovery.xml");
                string goodXml = "<pins><i g='Apps' n='Sample' t='sample.exe'/><group name='Apps' lane='1'/></pins>";
                File.WriteAllText(pathForRecovery + ".bak", goodXml);
                File.WriteAllText(pathForRecovery, "<pins>");
                var recovered = Lumen.ReadLayout(pathForRecovery);
                Check(recovered.Element("i") != null && Directory.GetFiles(tempDir, "layoutRecovery.xml.damaged-*").Length == 1,
                    "Recover malformed XML and retain damaged input");
                File.Delete(pathForRecovery);
                Check(Lumen.ReadLayout(pathForRecovery).Element("group") != null && File.Exists(pathForRecovery),
                    "Use valid backup before legacy import");
                File.WriteAllText(pathForRecovery, "<pins><group name='x' rows='invalid'/></pins>");
                Check(Lumen.ReadLayout(pathForRecovery).Element("i") != null, "Recover invalid layout attributes");
                File.WriteAllText(pathForRecovery, "<wrongRoot/>");
                File.WriteAllText(pathForRecovery + ".bak", "<wrongRoot/>");
                bool rejectedInvalid = false;
                try { Lumen.ReadLayout(pathForRecovery); } catch (InvalidDataException) { rejectedInvalid = true; }
                Check(rejectedInvalid && File.ReadAllText(pathForRecovery) == "<wrongRoot/>", "Reject invalid backup without overwriting main file");
                var testPinA = new Tile(Lumen.StandaloneGroupKey, "Twins", @"C:\DemoA\Twins.lnk", @"C:\launcher.exe");
                var testPinB = new Tile(Lumen.StandaloneGroupKey, "Twins", @"C:\DemoB\Twins.lnk", @"C:\launcher.exe");
                win.pins.Add(testPinA);
                win.pins.Add(testPinB);
                win.UnpinTarget(new Tile("", "Twins", testPinA.Target, testPinA.Icon));
                Check(!win.pins.Contains(testPinA) && win.pins.Contains(testPinB), "Unpin preserves same-name targets with shared icon");
                win.pins.Add(testPinA);
                win.UnpinTarget(new Tile("", "Twins", @"shell:AppsFolder\Demo.Unknown"));
                Check(win.pins.Contains(testPinA) && win.pins.Contains(testPinB), "Ambiguous unpin has no effect");
                win.UnpinTarget(testPinA);
                win.UnpinTarget(new Tile("", "Twins", @"shell:AppsFolder\Demo.Unrelated"));
                Check(win.pins.Contains(testPinB), "Matching display name alone never authorizes unpin");
                win.UnpinTarget(testPinB);

                // Cross-representation .lnk vs shell:AppsFolder\exe deduplication & argument distinction
                {
                    string crDir = Directory.CreateDirectory(Path.Combine(tempDir, "crossrep")).FullName;
                    string fakeExe = Path.Combine(crDir, "AsepriteTest.exe");
                    File.WriteAllBytes(fakeExe, new byte[] { 0x4D, 0x5A });
                    string lnkPath = Path.Combine(crDir, "AsepriteTest.lnk");
                    string safeLnkPath = Path.Combine(crDir, "AsepriteSafe.lnk");
                    object wsh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                    object sc1 = wsh.GetType().InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, wsh, new object[] { lnkPath });
                    sc1.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, sc1, new object[] { fakeExe });
                    sc1.GetType().InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc1, null);
                    object sc2 = wsh.GetType().InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, wsh, new object[] { safeLnkPath });
                    sc2.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, sc2, new object[] { fakeExe });
                    sc2.GetType().InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, sc2, new object[] { "--safe-mode" });
                    sc2.GetType().InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc2, null);

                    var lnkPin = new Tile("创作", "AsepriteTest", lnkPath, fakeExe);
                    win.pins.Add(lnkPin);
                    var shellAppTile = new Tile("", "AsepriteTest", @"shell:AppsFolder\" + fakeExe, "");
                    Check(win.IsPinned(shellAppTile), "Cross-rep shell:AppsFolder exe detected as pinned via existing .lnk");
                    var crMenu = MenuLabels(win.BuildTileMenu(shellAppTile));
                    Check(crMenu.Contains("从「开始」屏幕取消固定") && !crMenu.Contains("固定到「开始」屏幕"),
                        "Cross-rep shell:AppsFolder menu shows Unpin instead of Pin");
                    int crCountBefore = win.pins.Count;
                    win.Add(shellAppTile, Lumen.StandaloneGroupKey, null);
                    win.Add(shellAppTile, "创作", null);
                    win.Add(shellAppTile, "工具", null);
                    Check(win.pins.Count == crCountBefore, "Cross-rep Add from outside does NOT create duplicate pin");
                    string crSyncDir = Directory.CreateDirectory(Path.Combine(crDir, "sync")).FullName;
                    LumenCloudSync.SaveSyncedSnapshot(crSyncDir, new[] { "baseline" });
                    win.ApplyCloudSyncDelta(new System.Collections.Generic.List<string> { "baseline", fakeExe }, crSyncDir);
                    Check(win.pins.Count == crCountBefore, "Cross-rep CloudSync does NOT create duplicate standalone pin");
                    var safeTile = new Tile("", "Aseprite Safe", safeLnkPath, fakeExe);
                    Check(!win.IsPinned(safeTile), "Same exe with distinct Arguments (--safe-mode) stays distinct");
                    var aliasPin = new Tile("工具", "Aseprite alias", fakeExe, fakeExe);
                    win.pins.Add(aliasPin);
                    win.UnpinTarget(shellAppTile);
                    Check(win.pins.Contains(aliasPin) && win.pins.Contains(lnkPin), "Ambiguous exact and alias matches preserve both pins");
                    win.pins.Remove(aliasPin);
                    var samePathPin = new Tile("工具", "Aseprite duplicate", lnkPath, fakeExe);
                    win.pins.Add(samePathPin);
                    win.UnpinTarget(new Tile("", "Aseprite", lnkPath, fakeExe));
                    Check(win.pins.Contains(samePathPin) && win.pins.Contains(lnkPin), "Duplicate exact paths need a specific pin");
                    win.pins.Remove(samePathPin);
                    var oldStamp = File.GetLastWriteTimeUtc(lnkPath);
                    var originalShortcut = File.ReadAllBytes(lnkPath);
                    File.Copy(safeLnkPath, lnkPath, true);
                    File.SetLastWriteTimeUtc(lnkPath, oldStamp);
                    win.UnpinTarget(shellAppTile);
                    Check(win.pins.Contains(lnkPin), "Retargeted shortcut survives stale unpin even with preserved timestamp");
                    File.WriteAllBytes(lnkPath, originalShortcut);
                    File.SetLastWriteTimeUtc(lnkPath, oldStamp.AddSeconds(2));
                    Check(win.IsPinned(shellAppTile), "Changed shortcut refreshes pinned status");


                    win.UnpinTarget(shellAppTile);
                    Check(!win.pins.Contains(lnkPin), "Cross-rep UnpinTarget via shell:AppsFolder cleanly removes .lnk pin");
                }
                string realLayoutFile = win.file;
                var priorTargets = win.pins.Select(t => t.Target).ToArray();
                try {
                    win.file = Path.Combine(tempDir, Guid.NewGuid().ToString("N"), "pins.xml");
                    win.pins.Add(testPinA);
                    Check(!win.Save() && win.pins.Select(t => t.Target).SequenceEqual(priorTargets), "Failed save restores previous layout");
                } finally { win.file = realLayoutFile; }
            }


            Console.WriteLine("ISOLATED_SUITE_PASSED");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex.ToString());
            return 1;
        }

    }
}
