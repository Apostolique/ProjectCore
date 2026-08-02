using System;
using System.Collections.Generic;
using Apos.Shapes;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Content;

namespace GameProject {
    public enum Sfx { Sniper, Shotgun, Death, Break, Robot, Error, Ice }
    public enum Track { None, Break, Abstract }

    /// <summary>
    /// Sounds, music and the font. Every effect goes through <see cref="Play"/>, which is where
    /// the pitch variation and the per-sound cap live, so a wave of twenty kills is not twenty
    /// identical triggers at full volume.
    /// </summary>
    public class AssetManager : IDisposable {
        /// <summary>Plays of one sound allowed inside <see cref="CapWindow"/>.</summary>
        const int CapPerSound = 4;
        const float CapWindow = 0.09f;
        const float PitchVariation = 0.15f;
        const float FadeSpeed = 0.6f;

        public ShapeFont Font { get; }

        /// <summary>Pulls the music down under a boss. 1 is full, 0 is silent.</summary>
        public float Duck { get; set; } = 1f;
        public float MusicVolume { get; set; } = 0.32f;
        public float SfxVolume { get; set; } = 0.8f;

        public AssetManager(ContentManager content) {
            Font = new ShapeFont(TitleContainer.OpenStream($"{content.RootDirectory}/Jura-Bold.ttf"));

            _sfx[(int)Sfx.Sniper] = content.Load<SoundEffect>("sniper_shot");
            _sfx[(int)Sfx.Shotgun] = content.Load<SoundEffect>("shotgun_shot");
            _sfx[(int)Sfx.Death] = content.Load<SoundEffect>("Death");
            _sfx[(int)Sfx.Break] = content.Load<SoundEffect>("BREAK_HIT_Celery_2");
            _sfx[(int)Sfx.Robot] = content.Load<SoundEffect>("Robot_Servo_006");
            _sfx[(int)Sfx.Error] = content.Load<SoundEffect>("sfx_error");
            _sfx[(int)Sfx.Ice] = content.Load<SoundEffect>("axe_ice_005");

            // Both stay alive and looping so a switch is a volume tween. Creating and disposing
            // the instance per call is what made a crossfade impossible before.
            _tracks[(int)Track.Break] = content.Load<SoundEffect>("break_space").CreateInstance();
            _tracks[(int)Track.Abstract] = content.Load<SoundEffect>("AbstractAmbiences-Mix_ST_37").CreateInstance();
            foreach (SoundEffectInstance? t in _tracks) {
                if (t == null) continue;
                t.IsLooped = true;
                t.Volume = 0f;
            }
        }

        public void Play(Sfx sfx, float volume = 1f) {
            SoundEffect? se = _sfx[(int)sfx];
            if (se == null || volume <= 0f) return;

            ref Cap cap = ref _caps[(int)sfx];
            if (_now - cap.Since > CapWindow) {
                cap.Since = _now;
                cap.Count = 0;
            }
            if (cap.Count >= CapPerSound) return;
            cap.Count++;

            float pitch = (float)(_rng.NextDouble() * 2.0 - 1.0) * PitchVariation;
            se.Play(Math.Clamp(volume * SfxVolume, 0f, 1f), pitch, 0f);
        }

        public void SetTrack(Track track) => _wanted = track;

        public void Update(float dt) {
            _now += dt;

            for (int i = 0; i < _tracks.Length; i++) {
                SoundEffectInstance? t = _tracks[i];
                if (t == null) continue;

                float target = i == (int)_wanted ? MusicVolume * Duck : 0f;
                float v = t.Volume;
                v += Math.Clamp(target - v, -FadeSpeed * dt, FadeSpeed * dt);
                t.Volume = Math.Clamp(v, 0f, 1f);

                if (t.Volume > 0.001f && t.State != SoundState.Playing) t.Play();
                else if (t.Volume <= 0.001f && t.State == SoundState.Playing) t.Pause();
            }
        }

        public void Dispose() {
            Font.Dispose();
            foreach (SoundEffectInstance? t in _tracks) t?.Dispose();
            GC.SuppressFinalize(this);
        }

        struct Cap {
            public float Since;
            public int Count;
        }

        readonly SoundEffect?[] _sfx = new SoundEffect?[Enum.GetValues<Sfx>().Length];
        readonly SoundEffectInstance?[] _tracks = new SoundEffectInstance?[Enum.GetValues<Track>().Length];
        readonly Cap[] _caps = new Cap[Enum.GetValues<Sfx>().Length];
        readonly Random _rng = new Random();
        Track _wanted = Track.None;
        float _now;
    }
}
