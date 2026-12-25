using SDL;
using static SDL.SDL3;

namespace QmxRigControl.Audio;

/// <summary>A sound-card input as the operating system names it.</summary>
public sealed record AudioInputDevice(uint Id, string Name);

/// <summary>
/// Starts SDL's audio part once for the whole program and lists sound-card inputs. Only this project
/// knows about SDL (CLAUDE.md, Packages), so the library can be swapped without touching anything else.
/// </summary>
public static class SdlAudio
{
    private static readonly Lock Gate = new();
    private static bool _ready;

    /// <summary>Which SDL audio driver is in use ("wasapi", "coreaudio", "pipewire", "pulseaudio", "alsa"…).</summary>
    public static string? Driver { get; private set; }

    /// <summary>Start SDL audio if it isn't already. <paramref name="driver"/> forces a driver (tests use "disk").</summary>
    /// <exception cref="AudioException">SDL could not start (the message says why).</exception>
    public static void EnsureStarted(string? driver = null, IReadOnlyDictionary<string, string>? hints = null)
    {
        lock (Gate)
        {
            if (_ready) return;
            if (driver != null) SDL_SetHint("SDL_AUDIO_DRIVER", driver);
            if (hints != null) foreach (var (k, v) in hints) SDL_SetHint(k, v);
            if (!SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_AUDIO))
                throw new AudioException($"Sound could not be started: {SDL_GetError()}");
            Driver = SDL_GetCurrentAudioDriver();
            _ready = true;
        }
    }

    /// <summary>Stop SDL audio (the end of the program, or between tests).</summary>
    public static void Shutdown()
    {
        lock (Gate)
        {
            if (!_ready) return;
            SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_AUDIO);
            _ready = false;
            Driver = null;
        }
    }

    /// <summary>Every sound-card input the system offers right now.</summary>
    public static IReadOnlyList<AudioInputDevice> RecordingDevices()
    {
        EnsureStarted();
        var list = new List<AudioInputDevice>();
        using var ids = SDL_GetAudioRecordingDevices();
        if (ids == null) return list;
        for (int i = 0; i < ids.Count; i++)
            list.Add(new AudioInputDevice((uint)ids[i], SDL_GetAudioDeviceName(ids[i]) ?? $"Input {(uint)ids[i]}"));
        return list;
    }

    /// <summary>
    /// The radio's own sound card, guessed by name: one with "QMX" or "QDX" in it, else "QRP Labs".
    /// UNVERIFIED: what name each system gives the radio's USB audio (CLAUDE.md). Null if none matches.
    /// </summary>
    public static AudioInputDevice? GuessRadio(IReadOnlyList<AudioInputDevice> devices) =>
        devices.FirstOrDefault(d => d.Name.Contains("QMX", StringComparison.OrdinalIgnoreCase)
                                    || d.Name.Contains("QDX", StringComparison.OrdinalIgnoreCase))
        ?? devices.FirstOrDefault(d => d.Name.Contains("QRP Labs", StringComparison.OrdinalIgnoreCase));
}

public sealed class AudioException(string message) : Exception(message);
