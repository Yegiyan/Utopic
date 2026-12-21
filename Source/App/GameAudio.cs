using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Content;

namespace Utopic;

internal enum GameSound
{
    BoatDestroy, Button, Error, Fish1, Fish2, GameOver, HurricaneDestroy,
    HurricaneSpawn, RainCrops, RebelDestroy, RoundEnd, StormDestroy
}

internal enum AudioChannel { Master, Gameplay, Weather, Interface, RoundOver }

internal sealed class GameAudio : IDisposable
{
    public const int DefaultVolume = 100;
    private const float MaximumMasterGain = 0.15f;
    private readonly Dictionary<GameSound, SoundEffectInstance> sounds = [];
    private readonly int[] levels = new int[Enum.GetValues<AudioChannel>().Length];

    public int Volume
    {
        get => this[AudioChannel.Master];
        set => this[AudioChannel.Master] = value;
    }

    public int this[AudioChannel channel]
    {
        get => levels[(int)channel];
        set
        {
            int bounded = Math.Clamp(value, 0, 100);
            if (levels[(int)channel] == bounded) return;

            levels[(int)channel] = bounded;
            foreach (var (cue, sound) in sounds)
                sound.Volume = CueVolume(cue);
        }
    }

    private float CueVolume(GameSound cue)
    {
        float gain = cue switch
        {
            GameSound.Button => 0.45f,
            GameSound.RainCrops or GameSound.Fish1 or GameSound.Fish2 => 0.35f,
            _ => 0.6f
        };
        AudioChannel channel = cue switch
        {
            GameSound.RoundEnd => AudioChannel.RoundOver,
            GameSound.Button or GameSound.Error => AudioChannel.Interface,
            GameSound.HurricaneDestroy or GameSound.HurricaneSpawn or GameSound.RainCrops or GameSound.StormDestroy
                => AudioChannel.Weather,
            _ => AudioChannel.Gameplay
        };
        float masterGain = MaximumMasterGain * (Volume / 100f);
        return gain * masterGain * (this[channel] / 100f);
    }

    public GameAudio(ContentManager content)
    {
        Array.Fill(levels, DefaultVolume);
        try
        {
            SoundEffect.Initialize();
        }
        catch (NoAudioHardwareException)
        {
            return;
        }

        foreach (var (cue, asset) in new (GameSound, string)[]
        {
            (GameSound.BoatDestroy, "BOAT_DESTROY"),
            (GameSound.Button, "BUTTON"),
            (GameSound.Error, "ERROR"),
            (GameSound.Fish1, "FISH_1"),
            (GameSound.Fish2, "FISH_2"),
            (GameSound.GameOver, "GAME_OVER"),
            (GameSound.HurricaneDestroy, "HURRICANE_DESTROY"),
            (GameSound.HurricaneSpawn, "HURRICANE_SPAWN"),
            (GameSound.RainCrops, "RAIN_CROPS"),
            (GameSound.RebelDestroy, "REBEL_DESTROY"),
            (GameSound.RoundEnd, "ROUND_END"),
            (GameSound.StormDestroy, "STORM_DESTROY")
        })
        {
            var sound = content.Load<SoundEffect>("assets/audio/" + asset).CreateInstance();
            sound.Volume = CueVolume(cue);
            sounds.Add(cue, sound);
        }
    }

    public void Play(GameSound cue)
    {
        if (!sounds.TryGetValue(cue, out var sound)) return;
        // One voice per cue keeps simultaneous events from stacking the same sample.
        if (sound.State == SoundState.Stopped)
            sound.Play();
    }

    public bool IsPlaying(GameSound cue) =>
        sounds.TryGetValue(cue, out var sound) && sound.State == SoundState.Playing;

    public void StopAll(GameSound? except = null)
    {
        foreach (var (cue, sound) in sounds)
            if (cue != except)
                sound.Stop();
    }

    public void Dispose()
    {
        foreach (var sound in sounds.Values)
            sound.Dispose();
        sounds.Clear();
    }
}
