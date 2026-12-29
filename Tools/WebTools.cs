// Web tools: a quick web search, a Google page in the browser, and asking Claude as a last resort.
partial class AgentWindow
{
    async Task<string> WebTool(string name, Func<string, string> Arg)
    {
        switch (name)
        {
            case "web_search":
                var html = await http.GetStringAsync("https://html.duckduckgo.com/html/?q=" + Uri.EscapeDataString(Arg("query")));
                var found = Regex.Matches(html, "class=\"result__(?:a|snippet)\"[^>]*>(.*?)</a>", RegexOptions.Singleline)
                    .Take(10).Select(m => WebUtility.HtmlDecode(Regex.Replace(m.Groups[1].Value, "<.*?>", "")));
                return string.Join("\n", found) is { Length: > 0 } hits ? hits : "No results.";
            case "ask_claude":
                var question = Arg("question");
                // Last resort: only if the user names Claude, or a web search was already tried for this request.
                var last = messages.Last(m => (string)m["role"] == "user");
                var searched = messages.Skip(messages.IndexOf(last))
                    .Any(m => (string)m["role"] == "tool" && (string)m["tool_name"] == "web_search");
                if (!searched && !((string)last["content"]).Contains("claude", StringComparison.OrdinalIgnoreCase))
                    return "Not yet. Answer from what you know, or use web_search first. Ask Claude only if that still fails.";
                // Always tell the user before anything leaves the PC.
                Say("Jarvis", "I'm not sure, so I'm asking Claude: " + question);
                status.Text = "Asking Claude...";
                await Speak("Let me ask Claude.");
                var answer = await AskClaude(question);
                Say("Claude", answer);
                return answer;
            case "google_in_browser":
                Process.Start(new ProcessStartInfo("https://www.google.com/search?q=" + Uri.EscapeDataString(Arg("query"))) { UseShellExecute = true });
                return "Opened in the browser.";
            default:
                return null;
        }
    }

    // Uses the Claude Code app signed in with your Claude plan, so no API key is needed.
    static async Task<string> AskClaude(string question)
    {
        var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "claude.exe");
        var start = new ProcessStartInfo(File.Exists(installed) ? installed : "claude")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath(),
            StandardOutputEncoding = Encoding.UTF8
        };
        // Answer only: no tools, so it cannot touch files or run anything.
        foreach (var argument in new[] { "-p", "--tools", "", "--strict-mcp-config" }) start.ArgumentList.Add(argument);
        start.Environment.Remove("ANTHROPIC_API_KEY");

        Process process;
        try { process = Process.Start(start); }
        catch (Exception) { return "Claude Code is not installed on this PC. Tell the user."; }
        using (process)
        using (var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2)))
        {
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            await process.StandardInput.WriteAsync("Answer briefly in plain sentences. " + question);
            process.StandardInput.Close();
            try { await process.WaitForExitAsync(limit.Token); }
            catch (OperationCanceledException) { process.Kill(true); return "Claude took too long to answer."; }
            var text = (await output).Trim();
            return process.ExitCode == 0 && text.Length > 0 ? text : "Claude error: " + text + " " + (await error).Trim();
        }
    }
}
