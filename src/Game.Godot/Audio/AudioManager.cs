using Game.Application;
using Game.Application.Mods;
using Game.Core.Definitions;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.Audio;

public partial class AudioManager : Node
{
	private const string SfxBusName = "SFX";

	public static AudioManager Instance { get; private set; } = null!;

	private AudioStreamPlayer _bgmPlayer = null!;
	private AudioStreamPlayer _sfxPlayer = null!;
	private AudioStreamPlaybackPolyphonic _sfxPlayback = null!;
	private string? _currentBgmReference;
	private string[] _bgmPlaylist = [];
	private int _lastPlaylistIndex = -1;
	private int _bgmSuspensionCount;
	private long _playbackGeneration;
	private bool _bgmPausedBeforeSuspension;

	private BoundSounds _sounds = null!;
	private SoundBinding? _music;
	private Game.StateOwner _musicOwner;
	private int _boundIndex;
	private int _playsLeft;
	private bool _unfocused;

	internal bool MuteForFocus => _unfocused && Game.IsInitialized && Game.ContentRepository.Sounds.Enabled;
	internal string? CurrentTrack => _currentBgmReference;
	internal int BoundCount => _sounds.Count;
	internal bool Playing(string key) => _sounds.Playing(key);
	internal void StopBoundSounds() => _sounds.Clear();
	internal void StopBoundSounds(Node target) => _sounds.StopFor(target);

	public override void _Notification(int what)
	{
		if (what != NotificationApplicationFocusOut && what != NotificationApplicationFocusIn) return;
		_unfocused = what == NotificationApplicationFocusOut;
		if (_unfocused) _sounds?.StopVoices();
		if (Game.IsInitialized && Game.ContentRepository.Sounds.Enabled)
			AudioServer.SetBusMute(AudioServer.GetBusIndex("Bgm"), MuteForFocus || !Game.UserSettings.Current.MusicEnabled);
	}

	public override void _Process(double delta)
	{
		if (_sounds.Count != 0) _sounds.Advance(delta);
		if (_music != null && !_musicOwner.IsCurrent) StopBgm();
	}

	internal SoundResult Present(Node target, SoundContext context, Func<bool> current)
	{
		var catalog = Game.ContentRepository.Sounds;
		if (!catalog.Enabled) return default;
		var voice = catalog.Resolve(context, SoundChannel.Voice);
		return new(_sounds.Offer(target, catalog.Resolve(context, SoundChannel.Sfx), current),
			Game.Dialogue.Voice == DialogueLanguages.Muted || _unfocused && voice != null ||
			_sounds.Offer(target, voice, current));
	}

	internal bool TrySceneMusic(SoundEvent scene, string? id = null)
	{
		var binding = Game.ContentRepository.Sounds.Resolve(new(scene, Detail: id), SoundChannel.Music);
		if (binding == null) return false;
		if (!binding.Restart && ReferenceEquals(binding, _music) && _musicOwner.IsCurrent &&
			(_bgmPlayer.Playing || _bgmPlayer.StreamPaused)) return true;
		return PlayBoundTrack(binding, 0, binding.Plays);
	}

	// Skip unavailable optional tracks without spending a play or touching the old playlist.
	private bool PlayBoundTrack(SoundBinding binding, int first, int remaining)
	{
		for (int offset = 0; offset < binding.Tracks.Count; offset++)
		{
			int index = (first + offset) % binding.Tracks.Count;
			string key = binding.Tracks[index];
			var stream = AssetResolver.LoadAudio(key);
			if (stream == null) continue;
			_bgmPlaylist = [];
			_lastPlaylistIndex = -1;
			_music = binding;
			_musicOwner = Game.CaptureOwner();
			_boundIndex = index;
			_playsLeft = remaining == 0 ? -1 : remaining - 1;
			StartBgm(key, stream);
			return true;
		}
		return false;
	}

	public override void _Ready()
	{
		_bgmPlayer = GetNode<AudioStreamPlayer>("%BgmPlayer");
		_sfxPlayer = GetNode<AudioStreamPlayer>("%SfxPlayer");
		_bgmPlayer.Finished += OnBgmPlayerFinished;
		InitializeSfxPlayback();
		Instance = this;
	}

	public void PlayBgm(string? reference)
	{
		if (string.IsNullOrWhiteSpace(reference))
		{
			return;
		}

		if (_music != null && AssetResolver.LoadAudio(reference.Trim()) == null) return;
		_music = null;
		_musicOwner = default;
		_bgmPlaylist = [];
		_lastPlaylistIndex = -1;
		PlayResolvedBgm(reference.Trim());
	}

	public void PlayBgm(IReadOnlyList<string> references)
	{
		ArgumentNullException.ThrowIfNull(references);

		var normalizedReferences = references
			.Where(static reference => !string.IsNullOrWhiteSpace(reference))
			.Select(static reference => reference.Trim())
			.ToArray();

		if (normalizedReferences.Length == 0)
		{
			return;
		}

		if (normalizedReferences.Length == 1)
		{
			PlayBgm(normalizedReferences[0]);
			return;
		}

		if (_bgmPlaylist.SequenceEqual(normalizedReferences) && _bgmPlayer.Playing) return;
		if (_music != null)
		{
			normalizedReferences = normalizedReferences.Where(id => AssetResolver.LoadAudio(id) != null).ToArray();
			if (normalizedReferences.Length == 0) return;
			_music = null;
			_musicOwner = default;
		}
		_bgmPlaylist = normalizedReferences;
		PlayPlaylistIndex(PickNextPlaylistIndex());
	}

	public void StopBgm()
	{
		_bgmPlaylist = [];
		_lastPlaylistIndex = -1;
		_music = null;
		_musicOwner = default;
		_currentBgmReference = null;
		_bgmPlayer.Stop();
		_bgmPlayer.Stream = null;
	}

	internal void ValidateForSwitch()
	{
		if (!IsInstanceValid(_bgmPlayer) || !IsInstanceValid(_sfxPlayer) ||
			_bgmPlayer.IsQueuedForDeletion() || _sfxPlayer.IsQueuedForDeletion() ||
			_sfxPlayer.Stream is not AudioStreamPolyphonic)
			throw new InvalidOperationException("音频播放器未就绪，无法切换 MOD。");
	}

	internal void ResetForSwitch()
	{
		_playbackGeneration++;
		_bgmSuspensionCount = 0;
		_bgmPausedBeforeSuspension = false;
		StopBgm();
		_bgmPlayer.StreamPaused = false;
		_sounds.Clear();
		_sfxPlayer.Stop();
		InitializeSfxPlayback();
	}

	public IDisposable SuspendBgm()
	{
		if (_bgmSuspensionCount == 0)
		{
			_bgmPausedBeforeSuspension = _bgmPlayer.StreamPaused;
		}

		_bgmSuspensionCount += 1;
		_bgmPlayer.StreamPaused = true;
		return new BgmSuspension(this, _playbackGeneration);
	}

	public void PlaySfx(string? reference)
	{
		if (string.IsNullOrWhiteSpace(reference) || !Game.UserSettings.Current.SfxEnabled)
		{
			return;
		}

		var stream = AssetResolver.LoadAudio(reference);
		if (stream is null)
		{
			return;
		}

		var playbackId = _sfxPlayback.PlayStream(stream, bus: SfxBusName);
		if (playbackId == AudioStreamPlaybackPolyphonic.InvalidId)
		{
			Game.Logger.Warning($"SFX polyphony exhausted, dropped sound: {reference}");
		}
	}

	private void OnBgmPlayerFinished()
	{
		if (_music is { } binding)
		{
			if (_bgmPlayer.Playing) return;
			if (!_musicOwner.IsCurrent || _playsLeft == 0 ||
				!PlayBoundTrack(binding, _boundIndex + 1, Math.Max(0, _playsLeft))) StopBgm();
			return;
		}
		if (_bgmPlaylist.Length > 0)
		{
			PlayPlaylistIndex(PickNextPlaylistIndex());
			return;
		}

		if (!string.IsNullOrWhiteSpace(_currentBgmReference))
		{
			PlayResolvedBgm(_currentBgmReference);
		}
	}

	private void PlayPlaylistIndex(int index)
	{
		_lastPlaylistIndex = index;
		PlayResolvedBgm(_bgmPlaylist[index]);
	}

	private int PickNextPlaylistIndex()
	{
		if (_bgmPlaylist.Length == 1)
		{
			return 0;
		}

		var nextIndex = Random.Shared.Next(_bgmPlaylist.Length);
		if (nextIndex == _lastPlaylistIndex)
		{
			nextIndex = (nextIndex + 1) % _bgmPlaylist.Length;
		}

		return nextIndex;
	}

	private void PlayResolvedBgm(string reference)
	{
		if (_currentBgmReference == reference && _bgmPlayer.Playing)
		{
			return;
		}

		var stream = AssetResolver.LoadAudio(reference);
		if (stream is null)
		{
			return;
		}

		StartBgm(reference, stream);
	}

	private void StartBgm(string reference, AudioStream stream)
	{
		_currentBgmReference = reference;
		_bgmPlayer.Stream = stream;
		_bgmPlayer.Play();
		_bgmPlayer.StreamPaused = _bgmSuspensionCount > 0;
		Game.Logger.Info($"Playing BGM: {reference}");
	}

	private void ResumeBgm(BgmSuspension suspension)
	{
		if (!suspension.TryDispose())
		{
			return;
		}

		_bgmSuspensionCount -= 1;
		if (_bgmSuspensionCount == 0)
		{
			_bgmPlayer.StreamPaused = _bgmPausedBeforeSuspension;
		}
	}

	private void InitializeSfxPlayback()
	{
		if (_sfxPlayer.Stream is not AudioStreamPolyphonic)
		{
			throw new InvalidOperationException("SfxPlayer must use an AudioStreamPolyphonic stream.");
		}

		_sfxPlayer.Play();
		_sfxPlayback = _sfxPlayer.GetStreamPlayback() as AudioStreamPlaybackPolyphonic
			?? throw new InvalidOperationException("SfxPlayer playback is not AudioStreamPlaybackPolyphonic.");
		_sounds = new BoundSounds(_sfxPlayback);
	}

	private sealed class BgmSuspension(AudioManager owner, long generation) : IDisposable
	{
		private bool _isDisposed;

		public void Dispose() => owner.ResumeBgm(this);

		public bool TryDispose()
		{
			if (_isDisposed || generation != owner._playbackGeneration)
			{
				return false;
			}

			_isDisposed = true;
			return true;
		}
	}
}
