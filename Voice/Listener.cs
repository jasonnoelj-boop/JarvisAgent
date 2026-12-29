// Live microphone: hears you, waits for a pause, then turns your words into text with Whisper.
partial class AgentWindow
{
    WhisperProcessor whisper;
    WaveInEvent mic;
    readonly List<byte[]> heard = new();
    bool talking;
    int quiet;
    double noise = 0.01;

    async Task LoadSpeechModel()
    {
        var modelFile = Path.Combine(AppContext.BaseDirectory, "ggml-small.bin");
        if (!File.Exists(modelFile))
        {
            status.Text = "Downloading speech model (first run only)...";
            using (var download = await WhisperGgmlDownloader.Default.GetGgmlModelAsync(GgmlType.Small))
            using (var target = File.Create(modelFile + ".part"))
                await download.CopyToAsync(target);
            File.Move(modelFile + ".part", modelFile);
        }
        status.Text = "Loading speech model...";
        Program.Log("loading speech model");
        whisper = await Task.Run(() => WhisperFactory.FromPath(modelFile).CreateBuilder().WithLanguage("en").Build());
    }

    void ToggleLive()
    {
        if (mic != null)
        {
            mic.StopRecording();
            mic.Dispose();
            mic = null;
            heard.Clear();
            talking = false;
            live.Content = "Live: OFF";
            status.Text = "Ready.";
            return;
        }
        try
        {
            mic = new WaveInEvent { WaveFormat = new WaveFormat(16000, 16, 1), BufferMilliseconds = 100 };
            // Audio arrives on a background thread, so hand a copy to the window's thread.
            mic.DataAvailable += (sender, e) =>
            {
                var copy = new WaveInEventArgs(e.Buffer.Take(e.BytesRecorded).ToArray(), e.BytesRecorded);
                Dispatcher.BeginInvoke(new Action(() => OnAudio(sender, copy)));
            };
            mic.StartRecording();
            Program.Log("live on");
            live.Content = "Live: ON";
            status.Text = "Listening...";
        }
        catch (Exception e) { mic = null; Say("Error", "Microphone: " + e.Message); }
    }

    // Records while you speak and sends it after about 1 second of silence.
    async void OnAudio(object sender, WaveInEventArgs e)
    {
        // Ignore the mic while Jarvis is working or talking, so it does not hear itself.
        if (busy || mic == null) { heard.Clear(); talking = false; return; }

        double sum = 0;
        for (var i = 0; i + 1 < e.BytesRecorded; i += 2)
        {
            var sample = BitConverter.ToInt16(e.Buffer, i) / 32768.0;
            sum += sample * sample;
        }
        level = Math.Sqrt(sum / Math.Max(1, e.BytesRecorded / 2));
        var loud = level > Math.Max(0.015, noise * 3);
        heard.Add(e.Buffer.Take(e.BytesRecorded).ToArray());

        if (!talking)
        {
            if (loud) { talking = true; quiet = 0; status.Text = "Hearing you..."; }
            else
            {
                noise = noise * 0.95 + level * 0.05;
                if (heard.Count > 3) heard.RemoveAt(0);
            }
            return;
        }

        quiet = loud ? 0 : quiet + 1;
        if (quiet < 10 && heard.Count < 300) return;

        var audio = new MemoryStream();
        var writer = new WaveFileWriter(audio, new WaveFormat(16000, 16, 1));
        foreach (var chunk in heard) writer.Write(chunk, 0, chunk.Length);
        writer.Flush();
        audio.Position = 0;
        heard.Clear();
        talking = false;
        busy = true;
        try
        {
            status.Text = "Transcribing...";
            Program.Log($"transcribing {audio.Length} bytes");
            var words = await Task.Run(async () =>
            {
                var text = new StringBuilder();
                await foreach (var segment in whisper.ProcessAsync(audio)) text.Append(segment.Text);
                return text.ToString();
            });
            Program.Log("transcribed: " + words);
            words = Regex.Replace(words, @"\[.*?\]|\(.*?\)", "").Trim();
            if (words.Length > 1) await Handle(words);
        }
        catch (Exception ex) { Say("Error", ex.Message); }
        busy = false;
        status.Text = mic != null ? "Listening..." : "Ready.";
    }
}
