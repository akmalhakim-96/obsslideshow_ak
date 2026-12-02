namespace SlideBridge.Core;

/// <summary>In-memory OBS mixer for the demo host and UI tests.</summary>
public sealed class DemoAudio : IAudioMixer
{
    readonly object _gate = new();
    AudioState _state = new(true, null, new[] { new AudioInput("Mic/Aux", -6, false, true), new AudioInput("Desktop Audio", 0, false, true), new AudioInput("PowerPoint", -3, false, true), new AudioInput("Video intro", -10, false, false) });

    public AudioState Current { get { lock (_gate) return _state; } }
    public event Action<AudioState>? Changed;

    public Task SetVolumeAsync(string input, double db) { Update(input, i => i with { Db = db }); return Task.CompletedTask; }
    public Task SetMuteAsync(string input, bool muted) { Update(input, i => i with { Muted = muted }); return Task.CompletedTask; }

    void Update(string name, Func<AudioInput, AudioInput> f)
    {
        AudioState next;
        lock (_gate) next = _state = _state with { Inputs = _state.Inputs.Select(i => i.Name == name ? f(i) : i).ToArray() };
        Changed?.Invoke(next);
    }
}
