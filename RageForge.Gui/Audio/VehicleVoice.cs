/* RAGEFORGE - Vehicle Voice */

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RageForge.Core.Audio;
using RageForge.Gta6.Audio;
using RageForge.Gta6.Vehicles;

namespace RageForge.Gui.Audio;

public sealed class VehicleVoice(Func<AudioLibrary?> library) : ISirenVoice, IDisposable
{
    private readonly Lock _gate = new();
    private readonly AudioPlayer _horn = new();
    private readonly AudioPlayer _siren = new();
    private readonly Dictionary<AudioStreamRef, DecodedAudio?> _decoded = [];
    private uint _sirenModel;

    public string? Status { get; private set; }

    public string Horn(uint model)
    {
        if (library() is not { } lib) return Status = "Audio banks are not available";
        AudioStreamRef? stream;
        lock (_gate) stream = lib.HornStreams(model).FirstOrDefault();
        if (stream is null) return Status = "No horn sound for this vehicle";
        if (Decode(lib, stream) is not { } audio) return Status = "The horn sound could not be decoded";
        _horn.Play(audio);
        return Status = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Horn {stream.Stream:x8}  {audio.Samples.Length / Math.Max(1, audio.Channels) / (double)Math.Max(1, audio.SampleRate):0.0} s");
    }

    public void Start(uint model, LightPattern pattern)
    {
        if (library() is not { } lib)
        {
            Status = "Audio banks are not available";
            return;
        }
        AudioStreamRef? stream;
        string source = "Siren";
        lock (_gate)
        {
            stream = lib.SirenStreams(model).FirstOrDefault();
            if (stream is null && lib.ResidentSirens().FirstOrDefault(s => s.Stream is not null) is { Stream: { } resident } shared)
            {
                stream = resident;
                source = $"Shared siren {shared.Label}";
            }
        }
        if (stream is null)
        {
            Status = "No siren sound for this vehicle";
            return;
        }
        if (Decode(lib, stream) is not { } audio)
        {
            Status = "The siren sound could not be decoded";
            return;
        }
        _sirenModel = model;
        _siren.Play(audio, loop: true);
        Status = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{source} {stream.Stream:x8}{(pattern.Lamps.Count > 0 ? $"  with pattern {pattern.Name:x8}" : "")}");
    }

    public void Stop(uint model)
    {
        if (model != 0 && model != _sirenModel) return;
        _siren.Stop();
        _sirenModel = 0;
        Status = "Siren off";
    }

    private DecodedAudio? Decode(AudioLibrary lib, AudioStreamRef stream)
    {
        lock (_gate)
        {
            if (_decoded.TryGetValue(stream, out var cached)) return cached;
            DecodedAudio? audio;
            try { audio = lib.Decode(stream); }
            catch (Exception ex) when (ex is System.IO.IOException or System.IO.InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException or NotSupportedException) { audio = null; }
            return _decoded[stream] = audio;
        }
    }

    public void Dispose()
    {
        _horn.Dispose();
        _siren.Dispose();
    }
}
