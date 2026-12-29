// File tools: remember, list, find, open and move, each with its safety limits.
partial class AgentWindow
{
    string root;

    async Task<string> FileTool(string name, Func<string, string> Arg)
    {
        switch (name)
        {
            case "remember":
                // The small model likes to save greetings, so only save when the user actually said "remember".
                var asked = (string)messages.Last(m => (string)m["role"] == "user")["content"];
                if (!asked.Contains("remember", StringComparison.OrdinalIgnoreCase))
                    return "Not saved: the user did not ask you to remember anything. Just reply.";
                File.AppendAllText(memoryFile, Arg("note") + Environment.NewLine);
                return "Saved.";
            case "list_files":
                var entries = Directory.EnumerateFileSystemEntries(Safe(Arg("folder")))
                    .Select(p => Path.GetRelativePath(root, p).Replace('\\', '/') + (Directory.Exists(p) ? "/" : ""))
                    .ToList();
                var shown = string.Join("\n", entries.Take(40));
                if (entries.Count > 40) shown += $"\n...and {entries.Count - 40} more. Use find_files to search by name.";
                return shown.Length > 0 ? shown : "(empty)";
            case "find_files":
                var wanted = Arg("name");
                // Searched off the window's thread so the orb keeps moving.
                var list = await Task.Run(() => string.Join("\n",
                    Walk(root, 8)
                        .Where(p => Path.GetFileName(p).Contains(wanted, StringComparison.OrdinalIgnoreCase))
                        // Exact names first, then the ones nearest the top.
                        .OrderBy(p => Path.GetFileName(p).Equals(wanted, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                        .ThenBy(p => p.Count(c => c == '\\'))
                        .Take(20)
                        .Select(p => Path.GetRelativePath(root, p).Replace('\\', '/') + (Directory.Exists(p) ? "/" : ""))));
                return list.Length > 0 ? list : "No file or folder name contains that.";
            case "move_file":
                string from = Safe(Arg("source")), to = Safe(Arg("destination"));
                if (!File.Exists(from)) return "Source file does not exist. List the folder to get the exact file name, then try again.";
                if (Directory.Exists(to)) to = Path.Combine(to, Path.GetFileName(from));
                if (File.Exists(to) || Directory.Exists(to)) return "Destination already exists, nothing changed.";
                // Asks again now that Jarvis can reach your whole user folder.
                if (!Confirm($"Move\n{from}\n\nto\n{to}")) return "User said no.";
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Move(from, to);
                return $"Moved. {Path.GetRelativePath(root, from)} is now {Path.GetRelativePath(root, to)}";
            case "open_file":
                var target = Safe(Arg("path"));
                if (!File.Exists(target) && !Directory.Exists(target)) return "That file does not exist.";
                // Only programs and scripts still ask, so web text can't silently run one.
                var risky = new[] { ".exe", ".bat", ".cmd", ".com", ".ps1", ".vbs", ".js", ".wsf", ".msi", ".scr", ".hta", ".reg", ".jar", ".py" };
                if (risky.Contains(Path.GetExtension(target).ToLowerInvariant()) && !Confirm($"Run\n{target}")) return "User said no.";
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                return "Opened.";
            default:
                return null;
        }
    }

    // Lists everything under a folder, nearest first, without ever going into private or huge app folders.
    IEnumerable<string> Walk(string start, int depth)
    {
        var skip = new[] { "AppData", "node_modules" };
        // Caches inside Unity projects hold tens of thousands of files nobody asks for by name.
        var unityCaches = new[] { "Library", "Temp", "Logs", "obj" };
        // Skips hidden and system items, like the old "My Documents" shortcuts that loop forever.
        var options = new EnumerationOptions { IgnoreInaccessible = true };
        var level = new List<string> { start };
        for (var d = 0; d < depth && level.Count > 0; d++)
        {
            var next = new List<string>();
            foreach (var folder in level)
            {
                FileSystemInfo[] entries;
                try { entries = new DirectoryInfo(folder).GetFileSystemInfos("*", options); }
                catch { continue; }
                var unity = entries.Any(e => e.Name == "Assets") && entries.Any(e => e.Name == "ProjectSettings");
                foreach (var entry in entries)
                {
                    if (entry.Name.Length > 1 && entry.Name[0] == '.') continue;
                    yield return entry.FullName;
                    if (entry is DirectoryInfo && !skip.Contains(entry.Name, StringComparer.OrdinalIgnoreCase)
                        && !(unity && unityCaches.Contains(entry.Name)))
                        next.Add(entry.FullName);
                }
            }
            level = next;
        }
    }

    // AppData and dot-folders hold app settings and sign-ins, so they are left alone.
    bool Private(string full) => Path.GetRelativePath(root, full).Split('\\', '/')
        .Any(part => part.Equals("AppData", StringComparison.OrdinalIgnoreCase) || (part.Length > 1 && part[0] == '.' && part != ".."));

    string Safe(string path)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(root, path)));
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        if (!full.Equals(root, StringComparison.OrdinalIgnoreCase) && !full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new Exception("That path is outside the allowed folder.");
        if (Private(full)) throw new Exception("That is an app settings folder, which is off limits.");
        return full;
    }

    bool Confirm(string action)
    {
        Program.Log("asking: " + action.Replace('\n', ' '));
        var yes = MessageBox.Show(this, action + "?", "Allow this?", MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        Program.Log("answer: " + (yes ? "Yes" : "No"));
        return yes;
    }
}
