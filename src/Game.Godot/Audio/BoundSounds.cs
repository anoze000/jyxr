using Game.Application;
using Game.Core.Definitions;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.Audio;

// Only the presentation owner may keep a delayed sound alive. There is no game continuation.
internal sealed class BoundSounds(AudioStreamPlaybackPolyphonic playback)
{
    private sealed class Request(Node target, SoundBinding binding, AudioStream stream, Func<bool> valid)
    {
        internal readonly MediaOwner Owner = new(target);
        internal readonly SoundBinding Binding = binding;
        internal readonly Node Target = target;
        internal readonly AudioStream Stream = stream;
        internal double Remaining = binding.DelayMs;
        internal long Id = AudioStreamPlaybackPolyphonic.InvalidId;
        internal bool Current => Owner.IsCurrent && valid();
    }

    private readonly List<Request> _requests = [];
    internal int Count => _requests.Count;
    internal bool Playing(string key) => _requests.Any(r => r.Binding.Tracks[0] == key &&
        r.Id != AudioStreamPlaybackPolyphonic.InvalidId && playback.IsStreamPlaying(r.Id));

    internal bool Offer(Node target, SoundBinding? binding, Func<bool> current)
    {
        if (binding == null) return false;
        if (!Game.UserSettings.Current.SfxEnabled || !target.IsInsideTree() || target.GetTree().Paused ||
            target.IsQueuedForDeletion() || !current()) return true;
        var stream = AssetResolver.LoadAudio(binding.Tracks[0], binding.Channel == SoundChannel.Voice
            ? Game.Dialogue.VoiceLocale(Game.TextLanguage) : null);
        if (stream == null) return false;
        // Only replace a voice once the new resource is available. Distinct effects can overlap.
        for (int i = _requests.Count - 1; i >= 0; --i)
        {
            var old = _requests[i];
            if (!old.Current || (old.Id != AudioStreamPlaybackPolyphonic.InvalidId && !playback.IsStreamPlaying(old.Id)))
            {
                Remove(i);
                continue;
            }
            if (old.Binding.Channel != binding.Channel) continue;
            bool same = old.Target == target && old.Binding.Tracks[0] == binding.Tracks[0];
            if (same && !binding.Restart) return true;
            if (same || binding.Channel == SoundChannel.Voice) Remove(i);
        }
        if (_requests.Count >= 32) return true;
        var request = new Request(target, binding, stream, current);
        _requests.Add(request);
        if (request.Remaining == 0 && !Start(request)) Remove(_requests.Count - 1);
        return true;
    }

    private bool Start(Request request)
    {
        if (!request.Current) return false;
        request.Id = playback.PlayStream(request.Stream, bus: "SFX");
        if (request.Id != AudioStreamPlaybackPolyphonic.InvalidId) return true;
        Game.Logger.Warning($"声音并发已满，跳过 {request.Binding.Tracks[0]}。");
        return false;
    }

    internal void Advance(double delta)
    {
        for (int i = 0; i < _requests.Count;)
        {
            var row = _requests[i];
            if (!row.Current || !Game.UserSettings.Current.SfxEnabled ||
                (row.Id == AudioStreamPlaybackPolyphonic.InvalidId
                    ? (row.Remaining -= delta * 1000) <= 0 && !Start(row)
                    : !playback.IsStreamPlaying(row.Id)))
                Remove(i);
            else i++;
        }
    }

    private void Remove(int i)
    {
        var row = _requests[i];
        if (row.Id != AudioStreamPlaybackPolyphonic.InvalidId && playback.IsStreamPlaying(row.Id))
            playback.StopStream(row.Id);
        row.Owner.Dispose();
        _requests.RemoveAt(i);
    }

    internal void StopFor(Node target)
    {
        for (int i = _requests.Count - 1; i >= 0; --i)
            if (_requests[i].Target == target) Remove(i);
    }

    internal void StopVoices()
    {
        for (int i = _requests.Count - 1; i >= 0; --i)
            if (_requests[i].Binding.Channel == SoundChannel.Voice) Remove(i);
    }

    internal void Clear()
    {
        while (_requests.Count > 0) Remove(_requests.Count - 1);
    }
}

internal readonly record struct SoundResult(bool Sfx, bool Voice);
