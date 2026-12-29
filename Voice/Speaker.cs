// Jarvis's voice: Pocket TTS voices (and your cloned voice), the Windows voices, and the pitch slider.
partial class AgentWindow
{
    readonly SpeechSynthesizer voice = new();
    // Your voice sample lives in the project folder; a copy next to the installed app also works.
    static readonly string MyVoice = File.Exists(Path.Combine(AppContext.BaseDirectory, "myvoice.wav"))
        ? Path.Combine(AppContext.BaseDirectory, "myvoice.wav")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "JarvisAgent", "JarvisAgent", "myvoice.wav");
    bool cloneWarned;
    const string MyVoiceItem = "My voice (cloned)";
    const string PocketPrefix = "Pocket: ";
    static readonly string[] PocketVoices = { "alba", "anna", "azelma", "bill_boerst", "caro_davy", "charles", "cosette", "daan",
        "eponine", "estelle", "eve", "fantine", "george", "giovanni", "jane", "javert", "jean", "juergen", "lola", "marius",
        "mary", "michael", "paul", "peter_yearsley", "rafael", "stuart_bell", "vera" };
    readonly string voiceFile = Path.Combine(AppContext.BaseDirectory, "voice.txt");
    WaveInEvent recorder;
    WaveOutEvent player;
    Process voiceServer;
    readonly Slider pitch = new() { Minimum = 0.7, Maximum = 1.5, Value = 1, TickFrequency = 0.05, IsSnapToTickEnabled = true, Margin = new Thickness(0, 2, 0, 8) };
    readonly string pitchFile = Path.Combine(AppContext.BaseDirectory, "pitch.txt");

    // Mute: Jarvis answers in text only. Remembered in mute.txt between restarts.
    readonly Button mute = Pill("Mute: OFF");
    readonly string muteFile = Path.Combine(AppContext.BaseDirectory, "mute.txt");
    bool muted;

    void SetUpMute()
    {
        muted = File.Exists(muteFile) && File.ReadAllText(muteFile).Trim() == "on";
        mute.Content = muted ? "Mute: ON" : "Mute: OFF";
        mute.Click += (_, _) =>
        {
            muted = !muted;
            mute.Content = muted ? "Mute: ON" : "Mute: OFF";
            try { File.WriteAllText(muteFile, muted ? "on" : "off"); } catch { }
            // Stops anything already being said, straight away.
            if (muted) { voice.SpeakAsyncCancelAll(); player?.Stop(); }
        };
    }

    // VOICE list: your cloned voice (needs the Hugging Face sign-in), Pocket TTS's free voices, then Windows voices.
    void FillVoiceList()
    {
        if (File.Exists(MyVoice)) voices.Items.Add(MyVoiceItem);
        foreach (var name in PocketVoices) voices.Items.Add(PocketPrefix + name);
        foreach (var v in voice.GetInstalledVoices().Where(v => v.Enabled)) voices.Items.Add(v.VoiceInfo.Name);
        var savedVoice = File.Exists(voiceFile) ? File.ReadAllText(voiceFile).Trim() : "";
        voices.SelectedItem = voices.Items.Contains(savedVoice) ? savedVoice : PocketPrefix + "alba";
        voices.SelectionChanged += (_, _) => { try { File.WriteAllText(voiceFile, (string)voices.SelectedItem); } catch { } };
        voice.Rate = 1;
    }

    // The Windows voice is recorded to sound first, so the pitch slider and Stop talking work on it too.
    async Task SpeakWindows(string text, string name)
    {
        byte[] wav;
        try
        {
            var rate = voice.Rate;
            wav = await Task.Run(() =>
            {
                using var synth = new SpeechSynthesizer();
                if (name != null) synth.SelectVoice(name);
                synth.Rate = rate;
                var sound = new MemoryStream();
                synth.SetOutputToWaveStream(sound);
                synth.Speak(text);
                return sound.ToArray();
            });
        }
        catch (Exception e)
        {
            Program.Log("windows voice to sound failed: " + e.Message);
            var done = new TaskCompletionSource();
            EventHandler<SpeakCompletedEventArgs> finished = (_, _) => done.TrySetResult();
            voice.SpeakCompleted += finished;
            voice.SpeakAsync(text);
            await done.Task;
            voice.SpeakCompleted -= finished;
            return;
        }
        await Play(wav);
    }

    // Speaks with the voice picked in the VOICE list. If the voice server is not ready yet, the Windows voice fills in.
    async Task Speak(string text)
    {
        // Muted: text only. Nothing is sent to the voice server.
        if (muted) return;
        var choice = voices.SelectedItem as string ?? "";
        var server = choice == MyVoiceItem || choice.StartsWith(PocketPrefix);
        if (server)
        {
            try
            {
                if (choice == MyVoiceItem) await SpeakMine(text);
                else await SpeakPocket(text, choice[PocketPrefix.Length..]);
                return;
            }
            catch (Exception e) { Program.Log("voice server failed: " + e.Message); StartVoiceServer(); }
        }
        await SpeakWindows(text, server ? null : choice);
    }

    // One of Pocket TTS's free built-in voices: no sign-in needed.
    async Task SpeakPocket(string text, string name)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(text), "text");
        form.Add(new StringContent(name), "voice_url");
        var response = await http.PostAsync("http://localhost:8000/tts", form);
        if (!response.IsSuccessStatusCode) throw new Exception($"voice server said {(int)response.StatusCode}");
        await Play(await response.Content.ReadAsByteArrayAsync());
    }

    async Task SpeakMine(string text)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(text), "text");
        form.Add(new ByteArrayContent(await File.ReadAllBytesAsync(MyVoice)), "voice_wav", "myvoice.wav");
        var response = await http.PostAsync("http://localhost:8000/tts", form);
        if (!response.IsSuccessStatusCode)
        {
            var problem = await response.Content.ReadAsStringAsync();
            // The server only says "Internal Server Error"; the usual cause is a missing Hugging Face sign-in.
            if (!cloneWarned)
            {
                cloneWarned = true;
                Say("Voice", "Your cloned voice isn't working yet. It usually needs a Hugging Face sign-in: accept the terms at huggingface.co/kyutai/pocket-tts, then run: uvx hf auth login. Using the Windows voice for now.");
            }
            throw new Exception($"voice server said {(int)response.StatusCode}: {(problem.Length > 300 ? problem[^300..] : problem)}");
        }
        await Play(await response.Content.ReadAsByteArrayAsync());
    }

    // Plays a WAV file through the pitch slider.
    async Task Play(byte[] wav)
    {
        // Mute may have been pressed while the voice was still being made.
        if (muted) return;
        FixWavSizes(wav);
        using var reader = new WaveFileReader(new MemoryStream(wav));
        using var output = new WaveOutEvent();
        var done = new TaskCompletionSource();
        output.PlaybackStopped += (_, _) => done.TrySetResult();
        output.Volume = voice.Volume / 100f;
        // Changes how high or low the voice sounds without changing its speed. At 1 the voice plays untouched.
        var sound = reader.ToSampleProvider();
        output.Init(Math.Abs(pitch.Value - 1) < 0.01 ? sound : new SmbPitchShiftingSampleProvider(sound) { PitchFactor = (float)pitch.Value });
        player = output;
        output.Play();
        await done.Task;
        player = null;
    }

    // Pocket TTS streams its WAV, so the header holds placeholder sizes. Write the real ones.
    static void FixWavSizes(byte[] wav)
    {
        if (wav.Length < 44 || Encoding.ASCII.GetString(wav, 0, 4) != "RIFF") return;
        BitConverter.GetBytes(wav.Length - 8).CopyTo(wav, 4);
        var at = 12;
        while (at + 8 <= wav.Length)
        {
            var id = Encoding.ASCII.GetString(wav, at, 4);
            var size = BitConverter.ToInt32(wav, at + 4);
            if (id == "data")
            {
                BitConverter.GetBytes(wav.Length - at - 8).CopyTo(wav, at + 4);
                return;
            }
            if (size < 0) return;
            at += 8 + size + (size & 1);
        }
    }

    void StartVoiceServer()
    {
        if (voiceServer is { HasExited: false }) return;
        var uvx = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "uvx.exe");
        // winget puts it somewhere else than the official installer does.
        if (!File.Exists(uvx))
            uvx = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links", "uvx.exe");
        if (!File.Exists(uvx)) uvx = "uvx";
        // A voice server left over from a Jarvis that was force-closed keeps the port and can get stuck, so clear it out first.
        foreach (var old in Process.GetProcessesByName("pocket-tts"))
        {
            try { old.Kill(true); Program.Log("stopped a leftover voice server"); } catch { }
        }
        try
        {
            var start = new ProcessStartInfo(uvx, "--with tokenizers==0.23.3 pocket-tts serve")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            voiceServer = Process.Start(start);
            // The server's own messages go to voice-server.log next to Jarvis, for when a voice fails.
            var serverLog = Path.Combine(AppContext.BaseDirectory, "voice-server.log");
            File.WriteAllText(serverLog, $"--- started {DateTime.Now} ---{Environment.NewLine}");
            DataReceivedEventHandler write = (_, e) =>
            {
                if (e.Data == null) return;
                lock (serverLog) { try { File.AppendAllText(serverLog, e.Data + Environment.NewLine); } catch { } }
            };
            voiceServer.OutputDataReceived += write;
            voiceServer.ErrorDataReceived += write;
            voiceServer.BeginOutputReadLine();
            voiceServer.BeginErrorReadLine();
        }
        catch (Exception e) { Program.Log("voice server: " + e.Message); }
    }

    // Saves a sample of your voice for cloning.
    void ToggleRecording()
    {
        if (recorder != null)
        {
            recorder.StopRecording();
            return;
        }
        if (busy) return;
        if (mic != null) ToggleLive();
        try
        {
            recorder = new WaveInEvent { WaveFormat = new WaveFormat(24000, 16, 1) };
            var writer = new WaveFileWriter(MyVoice, recorder.WaveFormat);
            recorder.DataAvailable += (_, e) => writer.Write(e.Buffer, 0, e.BytesRecorded);
            recorder.RecordingStopped += (_, _) =>
            {
                writer.Dispose();
                recorder.Dispose();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    recorder = null;
                    record.Content = "Record my voice";
                    Say("Voice", "Sample saved.");
                    StartVoiceServer();
                }));
            };
            recorder.StartRecording();
            record.Content = "Stop recording";
            Say("Voice", "Recording. Talk normally for about 20 seconds, then press Stop recording.");
        }
        catch (Exception e) { recorder = null; Say("Error", "Recording: " + e.Message); }
    }
}
