using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using BannerlordAnimationRender;

// Exercise the actual encoder with artificial BGRA frames and two generated
// tones. No window, process audio, game data or audio device is accessed.
internal static class RecordingAudioHarness
{
    private const int Rate = 48000, OffsetFrames = 18013, Width = 320, Height = 240;
    private const double Offset = OffsetFrames / (double)Rate;
    private static string _ffmpeg, _ffprobe, _root, _fixture;
    private static int _checks;
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    private static string FileInRun(string name) { return Path.Combine(_root, name); }
    private static string Q(string value) { return GameDirectorRecordingEncoder.Quote(value); }

    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "-hide_banner") return FakeEncoder(args);
        try
        {
            _ffmpeg = args[0]; _ffprobe = args[1]; _root = args[2];
            _fixture = typeof(RecordingAudioHarness).Assembly.Location;
            bool slow = args.Length == 4;
            string pcm = FileInRun("海寇 & 营地 原声.pcm");
            long initialSize = GeneratePcm(pcm);
            string silent = Record("silent", null, 0, 30, false);
            string movie = Record("海寇 & 斯特吉亚", pcm, Offset, 30, true);
            string videoHash = VideoHash(silent);
            Check(VideoHash(movie) == videoHash, "mux passes through the exact H.264 video packets");
            var video = Probe(movie, "v:0");
            var audio = Probe(movie, "a:0");
            Check(video.Length == 1 && video[0].codec_name == "h264" && video[0].nb_frames == "900" &&
                video[0].width == Width && video[0].height == Height, "30 seconds of 30 fps H.264");
            Check(audio.Length == 1 && audio[0].codec_name == "aac" && audio[0].channels == 2 &&
                audio[0].sample_rate == "48000", "48 kHz stereo AAC stream");
            Check(Near(video[0].duration, 30) && Near(audio[0].duration, 30), "both tracks have the requested duration");
            Check(Probe(silent, "a:0").Length == 0, "legacy Complete remains video only");
            string decoded = FileInRun("decoded.pcm");
            Run(_ffmpeg, "-v error -nostdin -n -i " + Q(movie) + " -map 0:a:0 -f s16le " + Q(decoded));
            byte[] samples = File.ReadAllBytes(decoded);
            int onset = FindOnset(samples);
            Check(Math.Abs(onset - Rate / 8) < 128, "first accepted video frame aligns with PCM to within 2.7 ms");
            Check(Rms(samples, .015, .10) < 50 && Rms(samples, .3, .7) > 4000, "warm-up tone removed and intended sound present");
            Check(Math.Abs(Crossings(samples, 0) - 110) < 3 && Math.Abs(Crossings(samples, 1) - 330) < 3,
                "distinct left and right tones survive encoding in their own channels");
            Check(Rms(samples, 29.5, 29.65) > 4000 && Rms(samples, 29.8, 29.98) < 50, "only the missing audio tail is padded");
            string shortVideo = Record("trim", pcm, Offset, 1, true);
            Check(Near(Probe(shortVideo, "a:0").Single().duration, 1), "long source trimmed to requested stop time");
            Check(new FileInfo(pcm).Length == initialSize, "encoder preserves the caller's audio file");
            Failures(pcm, slow);
            File.WriteAllText(FileInRun("recording-audio.json"), Json.Serialize(new {
                result = "passed", checks = _checks, game_started = false, device_accessed = false,
                synthetic_input = true, exercised_stall_watchdog = slow, sample = movie, video_sha256 = videoHash,
                video = video[0], audio = audio[0], decoded_onset_sample = onset, expected_onset_sample = Rate / 8
            }));
            return 0;
        }
        catch (Exception e) { Console.WriteLine("FAIL: " + e); return 1; }
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        ++_checks; Console.WriteLine("PASS: " + message);
    }

    private static long GeneratePcm(string path)
    {
        using (var file = new BinaryWriter(File.Open(path, FileMode.CreateNew)))
        {
            for (int i = -OffsetFrames; i < 30 * Rate - Rate / 4; ++i)
            {
                double phase = Math.PI * 2 * i / Rate;
                int amplitude = i >= 0 && i < Rate / 8 ? 0 : 11500;
                file.Write((short)(amplitude * Math.Sin((i < 0 ? 900 : 220) * phase)));
                file.Write((short)(amplitude * Math.Sin((i < 0 ? 900 : 660) * phase)));
            }
        }
        return new FileInfo(path).Length;
    }

    private static byte[] Picture(int channel)
    {
        var pixels = new byte[Width * Height * 4];
        for (int i = 0; i < pixels.Length; i += 4) { pixels[i + channel] = 190; pixels[i + 3] = 255; }
        return pixels;
    }

    private static string Record(string name, string pcm, double offset, double duration, bool audio, bool fixture = false)
    {
        string output = FileInRun(name + ".mp4");
        using (var encoder = new GameDirectorRecordingEncoder(fixture ? _fixture : _ffmpeg, output, Width, Height, 30))
        {
            encoder.TrySubmit(Picture(0), 0);
            if (duration == 30)
            {
                encoder.TrySubmit(Picture(1), 8);
                encoder.TrySubmit(Picture(2), 20);
            }
            if (pcm == null) encoder.Complete(duration);
            else encoder.CompleteWithAudio(duration, pcm, offset);
            // A second completion request must never change the first one.
            encoder.CompleteWithAudio(duration, "", 0);
            Check(encoder.WaitForCompletion(name == "stall" ? 45000 : 20000) && encoder.Success &&
                encoder.OutputPath == output && File.Exists(output), name + " video finalized " + encoder.Error);
            Check(encoder.HasAudio == audio && string.IsNullOrEmpty(encoder.AudioWarning) == (audio || pcm == null),
                name + " audio result " + encoder.AudioWarning);
            if (!audio) Check(Probe(output, "a:0").Length == 0, name + " does not claim a silent track is sound");
            Check(!File.Exists(output + ".partial.mp4"), name + " published a single completed output");
        }
        return output;
    }

    private static void Failures(string pcm, bool slow)
    {
        string invalid = FileInRun("invalid.pcm");
        File.WriteAllBytes(invalid, new byte[] { 1, 2, 3 });
        Record("incomplete", invalid, 0, 1, false);
        Record("missing", FileInRun("missing.pcm"), 0, 1, false);
        Record("bad-offset", pcm, double.NaN, 1, false);
        Record("no-overlap", pcm, 40, 1, false);
        string muted = FileInRun("muted.pcm");
        byte[] silence = new byte[Rate * 4 * 3];
        File.WriteAllBytes(muted, silence);
        Record("silence", muted, 0, 1, false);
        silence[0] = silence[silence.Length - 1] = 1;
        File.WriteAllBytes(muted, silence);
        Record("outside-trim", muted, 1, 1, false);
        using (File.Open(pcm, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Record("locked", pcm, Offset, 1, false);
        string failed = Record("mux-failure", pcm, Offset, 30, false, true);
        Check(VideoHash(failed) == VideoHash(FileInRun("silent.mp4")), "mux failure retains a playable original video");
        if (slow) Record("stall", pcm, Offset, 30, false, true);
        Check(Directory.GetFiles(_root, "*.partial.mp4").Length == 0, "success and fallback both remove temporary mux products");

        string destination = FileInRun("already-exists.mp4");
        using (var encoder = new GameDirectorRecordingEncoder(_ffmpeg, destination, Width, Height, 30))
        {
            encoder.TrySubmit(Picture(0), 0);
            File.WriteAllText(destination, "untouched");
            encoder.CompleteWithAudio(1, pcm, Offset);
            Check(encoder.WaitForCompletion(10000) && !encoder.Success && !encoder.HasAudio &&
                File.ReadAllText(destination) == "untouched", "destination created after start cannot be overwritten");
            Check(Probe(encoder.OutputPath, "v:0").Length == 1, "publish conflict leaves the recovery video intact");
        }
        string cancel = FileInRun("cancel.mp4");
        using (var encoder = new GameDirectorRecordingEncoder(_fixture, cancel, Width, Height, 30))
        {
            encoder.TrySubmit(Picture(0), 0); encoder.CompleteWithAudio(1, pcm, Offset);
            Check(SpinWait.SpinUntil(() => File.Exists(cancel + ".partial.mp4.running"), 5000), "controlled mux entered its second pass");
            encoder.Cancel("cancel audio");
            Check(encoder.WaitForCompletion(5000) && !encoder.Success && !File.Exists(cancel) && encoder.Error == "cancel audio",
                "cancelling a blocked mux closes the owned child and never publishes");
        }
        Check(Directory.GetFiles(_root, "*.partial.mp4").All(path => path == destination + ".partial.mp4" ||
            path == cancel + ".partial.mp4"), "no temporary AAC output remains after conflict or cancellation");
    }

    // A controlled stand-in for a failed or blocked second FFmpeg pass. The
    // first pass returns an actual playable video previously made by FFmpeg.
    private static int FakeEncoder(string[] args)
    {
        string output = args.Last();
        if (!args.Contains("-af"))
        {
            Console.OpenStandardInput().CopyTo(Stream.Null);
            File.Copy(Path.Combine(Path.GetDirectoryName(output), "silent.mp4"), output);
            return 0;
        }
        string input = args[Array.IndexOf(args, "-i") + 1];
        File.WriteAllText(output, "unfinished");
        File.WriteAllText(input + ".running", "fixture");
        if (Path.GetFileName(input).StartsWith("stall") || Path.GetFileName(input).StartsWith("cancel"))
            Thread.Sleep(60000);
        return 9;
    }

    private static int FindOnset(byte[] samples)
    {
        for (int i = 0; i < samples.Length; i += 4)
            if (Math.Abs((int)BitConverter.ToInt16(samples, i)) > 4000) return i / 4;
        return -1;
    }
    private static double Rms(byte[] samples, double begin, double end)
    {
        double sum = 0; int n = 0;
        for (int i = (int)(begin * Rate); i < (int)(end * Rate); ++i)
        {
            double value = BitConverter.ToInt16(samples, 4 * i);
            sum += value * value; ++n;
        }
        return Math.Sqrt(sum / n);
    }
    private static int Crossings(byte[] samples, int channel)
    {
        int count = 0;
        for (int n = Rate / 4; n < Rate * 3 / 4; ++n)
        {
            int p = n * 4 + channel * 2;
            if (BitConverter.ToInt16(samples, p) > 0 && BitConverter.ToInt16(samples, p - 4) <= 0) ++count;
        }
        return count;
    }
    private static bool Near(string actual, double expected)
    {
        return Math.Abs(double.Parse(actual, CultureInfo.InvariantCulture) - expected) < .002;
    }
    private sealed class StreamInfo
    {
        public string codec_name { get; set; }
        public string duration { get; set; }
        public string sample_rate { get; set; }
        public int channels { get; set; }
        public string nb_frames { get; set; }
        public int width { get; set; }
        public int height { get; set; }
    }
    private sealed class ProbeInfo { public StreamInfo[] streams { get; set; } }
    private static StreamInfo[] Probe(string video, string stream)
    {
        return Json.Deserialize<ProbeInfo>(Run(_ffprobe, "-v error -select_streams " + stream +
            " -show_entries stream=codec_name,duration,nb_frames,channels,sample_rate,width,height -of json " + Q(video))).streams;
    }
    private static string VideoHash(string video)
    {
        return Run(_ffmpeg, "-v error -nostdin -i " + Q(video) + " -map 0:v:0 -c:v copy -f hash -hash SHA256 -").Trim();
    }
    private static string Run(string tool, string arguments)
    {
        using (var process = new Process { StartInfo = new ProcessStartInfo { FileName = tool, Arguments = arguments,
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden } })
        {
            process.Start();
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(20000)) { process.Kill(); throw new TimeoutException(tool); }
            if (process.ExitCode != 0) throw new Exception(errors.Result);
            return output.Result;
        }
    }
}
