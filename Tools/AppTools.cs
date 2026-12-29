using System.Windows.Automation;

// App tools: open any app from the Start menu by name, and write text into an app without taking over the screen.
partial class AgentWindow
{
    async Task<string> AppTool(string name, Func<string, string> Arg)
    {
        switch (name)
        {
            case "open_app":
            {
                var wanted = Arg("name");
                var app = await ScreenTools.Run(() => AppTools.FindApp(wanted));
                if (app == null) return $"No app called '{wanted}' is in the Start menu. Try another name, or find_files for a file.";
                // Start menu apps open without asking, except uninstallers.
                if (app.Value.Name.Contains("uninstall", StringComparison.OrdinalIgnoreCase) && !Confirm($"Open\n{app.Value.Name}")) return "User said no.";
                // Already open: bring that window forward instead of starting another copy (Notepad would open a new window each time).
                var open = await ScreenTools.Run(() => AppTools.OpenWindow(app.Value.Name));
                if (open != IntPtr.Zero)
                {
                    AppTools.BringForward(open);
                    return $"Opened {app.Value.Name} (it was already open, so I brought it to the front).";
                }
                Process.Start(new ProcessStartInfo("explorer.exe", @"shell:AppsFolder\" + app.Value.Id) { UseShellExecute = true });
                return $"Opened {app.Value.Name}.";
            }
            case "type_text":
            {
                string window = Arg("window"), words = Arg("text");
                var field = await ScreenTools.Run(() => AppTools.FindTextField(window));
                if (field.Problem != null) return field.Problem;
                // Writing replaces what is in the box, so ask first if something is already there.
                if (field.OldText.Length > 0 &&
                    !Confirm($"Replace the text in\n{field.Window}\n\n(it starts: {(field.OldText.Length > 60 ? field.OldText[..60] + "..." : field.OldText)})\n\nwith your new text"))
                    return "User said no.";
                return await ScreenTools.Run(() => AppTools.SetText(field, words));
            }
            default:
                return null;
        }
    }
}

static class AppTools
{
    // Words people add that are not part of an app's name, like "notes app" or "the calculator program".
    static readonly string[] Filler = { "app", "apps", "application", "program", "the", "my" };

    // The same list Get-StartApps shows: every app in the Start menu with the ID Windows uses to launch it.
    public static List<(string Name, string Id)> StartApps()
    {
        var list = new List<(string, string)>();
        // The Windows shell wants a single-threaded helper thread for this.
        var reader = new Thread(() =>
        {
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                dynamic folder = shell.NameSpace("shell:AppsFolder");
                foreach (dynamic item in folder.Items()) list.Add(((string)item.Name, (string)item.Path));
            }
            catch (Exception e) { Program.Log("start apps: " + e.Message); }
        });
        reader.SetApartmentState(ApartmentState.STA);
        reader.Start();
        reader.Join(TimeSpan.FromSeconds(15));
        return list;
    }

    public static (string Name, string Id)? FindApp(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !Filler.Contains(w.ToLowerInvariant())).ToArray();
        var cleaned = words.Length > 0 ? string.Join(" ", words) : query;
        var best = StartApps()
            .Select(a => (app: a, score: Math.Max(ScreenTools.Score(a.Name, cleaned), ScreenTools.Score(a.Name, query))))
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score)
            // Uninstallers and help pages only when asked for by name.
            .ThenBy(x => x.app.Name.Contains("uninstall", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenBy(x => x.app.Name.Length)
            .FirstOrDefault();
        return best.score > 0 ? best.app : null;
    }

    // A visible window that belongs to this app: its title ends in " - App", is the app's name, or its program has that name.
    public static IntPtr OpenWindow(string appName)
    {
        var plain = appName.Replace(" ", "");
        return ScreenTools.TopWindows().Where(w =>
                w.Title.EndsWith(" - " + appName, StringComparison.OrdinalIgnoreCase) ||
                w.Title.Equals(appName, StringComparison.OrdinalIgnoreCase) ||
                ScreenTools.ProcessName(w.Handle).Equals(plain, StringComparison.OrdinalIgnoreCase))
            .Select(w => w.Handle).FirstOrDefault();
    }

    public static void BringForward(IntPtr window)
    {
        if (IsIconic(window)) ShowWindow(window, 9);
        SetForegroundWindow(window);
    }

    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);

    public class TextField
    {
        public AutomationElement Box;
        public string Window, OldText = "", Problem;
    }

    // Finds the main text box of a window by its title or app name, without bringing the window forward.
    // In Notepad, which keeps many old tabs, a new tab is opened first so nothing already written is touched.
    public static TextField FindTextField(string windowName)
    {
        (IntPtr Handle, string Title) target = default;
        // A freshly opened app may take a few seconds to show its window.
        for (var tries = 0; tries < 16 && target.Handle == IntPtr.Zero; tries++)
        {
            target = ScreenTools.TopWindows()
                .Select(w => (w, score: Math.Max(ScreenTools.Score(w.Title, windowName), ScreenTools.Score(ScreenTools.ProcessName(w.Handle), windowName))))
                .Where(x => x.score > 0).OrderByDescending(x => x.score).Select(x => x.w).FirstOrDefault();
            if (target.Handle == IntPtr.Zero) Thread.Sleep(500);
        }
        if (target.Handle == IntPtr.Zero) return new TextField { Problem = $"No open window matches '{windowName}'. Open the app first with open_app." };
        var window = AutomationElement.FromHandle(target.Handle);
        var field = new TextField { Window = target.Title, Box = MainBox(window) };
        if (ScreenTools.ProcessName(target.Handle).Equals("Notepad", StringComparison.OrdinalIgnoreCase) && field.Box != null && Read(field.Box).Length > 0)
        {
            var newTab = window.FindFirst(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                new PropertyCondition(AutomationElement.NameProperty, "Add New Tab")));
            if (newTab?.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke) == true)
            {
                ((InvokePattern)invoke).Invoke();
                for (var tries = 0; tries < 10; tries++)
                {
                    Thread.Sleep(300);
                    field.Box = MainBox(window);
                    if (field.Box != null && Read(field.Box).Length == 0) break;
                }
                field.Window = "a new Notepad tab";
            }
        }
        if (field.Box == null) return new TextField { Problem = $"{target.Title} has no text box I can write in." };
        field.OldText = Read(field.Box);
        return field;
    }

    public static string SetText(TextField field, string text)
    {
        ((ValuePattern)field.Box.GetCurrentPattern(ValuePattern.Pattern)).SetValue(text);
        return Regex.Replace(Read(field.Box), @"\s", "") == Regex.Replace(text, @"\s", "") ? $"Typed the text into {field.Window}." : $"Tried to type into {field.Window}, but the text did not show up.";
    }

    // The biggest visible text box that can be written to. Password boxes are never used.
    static AutomationElement MainBox(AutomationElement window)
    {
        var boxes = window.FindAll(TreeScope.Descendants, new AndCondition(
            new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document),
                            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false),
            new PropertyCondition(AutomationElement.IsEnabledProperty, true),
            new PropertyCondition(AutomationElement.IsPasswordProperty, false),
            new PropertyCondition(AutomationElement.IsValuePatternAvailableProperty, true)));
        return boxes.Cast<AutomationElement>()
            .Where(b => { try { return !((ValuePattern)b.GetCurrentPattern(ValuePattern.Pattern)).Current.IsReadOnly; } catch { return false; } })
            .OrderByDescending(b => b.Current.BoundingRectangle is var r && !r.IsEmpty ? r.Width * r.Height : 0)
            .FirstOrDefault();
    }

    static string Read(AutomationElement box)
    {
        try { return ((ValuePattern)box.GetCurrentPattern(ValuePattern.Pattern)).Current.Value ?? ""; }
        catch { return ""; }
    }
}
