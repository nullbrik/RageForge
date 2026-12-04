/* RAGEFORGE - Audio Player */

using System.IO;
using System.Runtime.InteropServices;
using NAudio.Wave;
using RageForge.Core.Audio;

namespace RageForge.Gui.Audio;

public sealed class AudioPlayer : IDisposable
{
    private WaveOutEvent? _out;
    private WaveStream? _stream;

    public event Action? Stopped;

    public bool IsPlaying => _out?.PlaybackState == PlaybackState.Playing;

    public void Play(DecodedAudio audio, bool loop = false)
    {
        Stop();
        var bytes = MemoryMarshal.AsBytes(audio.Samples.AsSpan()).ToArray();
        WaveStream raw = new RawSourceWaveStream(new MemoryStream(bytes), new WaveFormat(audio.SampleRate, 16, audio.Channels));
        _stream = loop ? new LoopStream(raw) : raw;
        var output = new WaveOutEvent { DesiredLatency = 150 };
        output.PlaybackStopped += (sender, _) =>
        {
            if (ReferenceEquals(sender, _out))
                Stopped?.Invoke();
        };
        output.Init(_stream);
        _out = output;
        output.Play();
    }

    public void Stop()
    {
        var o = _out;
        _out = null;
        o?.Stop();
        o?.Dispose();
        _stream?.Dispose();
        _stream = null;
    }

    public void Dispose() => Stop();

    private sealed class LoopStream(WaveStream source) : WaveStream
    {
        public override WaveFormat WaveFormat => source.WaveFormat;

        public override long Length => source.Length;

        public override long Position
        {
            get => source.Position;
            set => source.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int n = source.Read(buffer, offset + total, count - total);
                if (n == 0)
                {
                    if (source.Length == 0) break;
                    source.Position = 0;
                    continue;
                }
                total += n;
            }
            return total;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) source.Dispose();
            base.Dispose(disposing);
        }
    }
}
