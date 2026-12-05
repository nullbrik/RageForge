/* RAGEFORGE - GTA VI Game Cipher Client */

using System.Diagnostics;

namespace RageForge.Gta6.Rpf9;

public sealed class GameCipherClient : IRpf9Cipher, IDisposable
{
    private readonly Process _host;
    private readonly BinaryWriter _input;
    private readonly BinaryReader _output;
    private readonly Lock _gate = new();

    private GameCipherClient(Process host)
    {
        _host = host;
        _input = new BinaryWriter(host.StandardInput.BaseStream);
        _output = new BinaryReader(host.StandardOutput.BaseStream);
    }

    public static GameCipherClient? TryStart(string gameRoot, out string reason)
    {
        if (!GameExecutable.CanRun)
        {
            reason = "needs Windows x64 with AVX2";
            return null;
        }
        if (GameExecutable.Find(gameRoot) is not { } exe)
        {
            reason = "game executable not found";
            return null;
        }
        if (GameExecutable.BuildOf(exe) is null)
        {
            reason = "unsupported game build";
            return null;
        }
        if (Environment.ProcessPath is not { } self)
        {
            reason = "cannot start the cipher process";
            return null;
        }
        var start = new ProcessStartInfo(self)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        if (Path.GetFileNameWithoutExtension(self).Equals("dotnet", StringComparison.OrdinalIgnoreCase) && Environment.GetCommandLineArgs() is [var entry, ..])
            start.ArgumentList.Add(entry);
        start.ArgumentList.Add(GameExecutable.HostArgument);
        start.ArgumentList.Add(exe);
        Process? host = null;
        try
        {
            host = Process.Start(start) ?? throw new IOException("The cipher process did not start.");
            host.ErrorDataReceived += static (_, _) => { };
            host.BeginErrorReadLine();
            var client = new GameCipherClient(host);
            var handshake = Task.Run(client.Receive);
            if (!handshake.Wait(TimeSpan.FromSeconds(60)))
                throw new IOException("The cipher process did not answer.");
            handshake.GetAwaiter().GetResult();
            reason = string.Empty;
            return client;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or EndOfStreamException or AggregateException or System.ComponentModel.Win32Exception)
        {
            try { host?.Kill(); } catch (InvalidOperationException) { }
            host?.Dispose();
            reason = ex.Message;
            return null;
        }
    }

    private byte[] Receive()
    {
        if (!_output.ReadBoolean())
            throw new InvalidOperationException(_output.ReadString());
        return _output.ReadBytes(_output.ReadInt32());
    }

    private byte[] Call(Action<BinaryWriter> request)
    {
        lock (_gate)
        {
            try
            {
                request(_input);
                _input.Flush();
                return Receive();
            }
            catch (EndOfStreamException)
            {
                throw new IOException("The cipher process stopped.");
            }
        }
    }

    public ulong HeaderKey(byte selector) =>
        BitConverter.ToUInt64(Call(w => { w.Write((byte)1); w.Write(selector); }));

    public ulong BlockKey(uint keyId, ReadOnlySpan<byte> iv)
    {
        var copy = iv.ToArray();
        return BitConverter.ToUInt64(Call(w => { w.Write((byte)2); w.Write(keyId); w.Write(copy); }));
    }

    public void BlockReset(ulong context, ReadOnlySpan<byte> iv)
    {
        var copy = iv.ToArray();
        Call(w => { w.Write((byte)3); w.Write(context); w.Write(copy); });
    }

    public void BlockDecrypt(ulong context, Span<byte> data)
    {
        var copy = data.ToArray();
        Call(w => { w.Write((byte)4); w.Write(context); w.Write(copy.Length); w.Write(copy); }).CopyTo(data);
    }

    public void StreamDecrypt(uint keyId, ReadOnlySpan<byte> iv, Span<byte> data)
    {
        var ivCopy = iv.ToArray();
        var copy = data.ToArray();
        Call(w => { w.Write((byte)5); w.Write(keyId); w.Write(ivCopy); w.Write(copy.Length); w.Write(copy); }).CopyTo(data);
    }

    public void Dispose()
    {
        try
        {
            _input.Dispose();
            if (!_host.WaitForExit(2000)) _host.Kill();
        }
        catch (InvalidOperationException)
        {
        }
        _host.Dispose();
    }
}
