using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release lightweight RIFF/WAVE (16-bit PCM) decoder + AudioSource playback.
    /// Every file is loaded lazily, at most once, and only after a valid in-game room exists
    /// (callers guarantee that). Any failure is cached and falls back to a verified vanilla SoundID,
    /// so a missing/broken WAV can never mute the gun or throw into the game loop.
    /// </summary>
    internal static class WeaponAudio
    {
        private static readonly Dictionary<string, AudioClip> Clips =
            new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Failed =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static AudioSource _source;
        private static bool _sourceFailed;
        private static bool _shutdown;
        private static readonly HashSet<string> PlayLogged =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>release: hard safety ceiling for one-shot playback so a user-edited
        /// masterVolume/shotVolume/shootVolume combination can never push PlayOneShot above
        /// unity gain and clip the game's mix bus. Defaults (0.9 * 0.85 * 1.0 = 0.765) are
        /// unaffected; only values above 0.9 are trimmed.</summary>
        internal const float MaxPlayVolume = 0.9f;

        // release: per-frame hit-sound gate state (see AllowHitSoundThisFrame).
        private static int _hitSoundFrame = int.MinValue;
        private static object _hitSoundRoom;
        private static bool _hitSoundCreature;

        internal static float SafePlayVolume(float volume)
        {
            return Mathf.Clamp(volume, 0f, MaxPlayVolume);
        }

        /// <summary>
        /// release: multi-pellet weapons resolve every ray in the same frame. The shotgun fires
        /// 5 pellets and each pellet used to trigger its own Rock_Hit_Wall /
        /// Spear_Stick_In_Creature hit SFX, stacking 5 identical voices at the same position
        /// and clipping the game's mix bus (heard in-game as a torn/distorted gunshot while the
        /// same WAV plays clean in a browser). Keep only the first hit sound per room and per
        /// hit kind (wall / creature) per frame. Damage, particles and tracers are untouched.
        /// </summary>
        internal static bool AllowHitSoundThisFrame(object roomKey, bool creature, int frame)
        {
            if (roomKey == null) return false;
            if (frame == _hitSoundFrame && creature == _hitSoundCreature
                && ReferenceEquals(roomKey, _hitSoundRoom))
            {
                return false;
            }
            _hitSoundFrame = frame;
            _hitSoundCreature = creature;
            _hitSoundRoom = roomKey;
            return true;
        }

        internal static void ResetHitSoundGate()
        {
            _hitSoundFrame = int.MinValue;
            _hitSoundRoom = null;
            _hitSoundCreature = false;
        }

        internal static void Shutdown()
        {
            _shutdown = true;
            ResetHitSoundGate();
            if (_source != null)
            {
                try
                {
                    _source.Stop();
                }
                catch
                {
                }
                _source = null;
            }
        }

        internal static void ResetForNewSession()
        {
            _shutdown = false;
        }

        /// <summary>Load every clip referenced by this weapon; returns a short boot/evidence summary.</summary>
        internal static string PreloadWeapon(WeaponDef def)
        {
            if (def == null) return "wav=none";
            List<string> files = CollectFiles(def);
            int ok = 0;
            for (int i = 0; i < files.Count; i++)
            {
                if (GetClip(files[i]) != null) ok++;
            }
            return "wav=" + ok + "/" + files.Count + "(" + string.Join(",", files.ToArray()) + ")";
        }

        private static List<string> CollectFiles(WeaponDef def)
        {
            List<string> files = new List<string>();
            AddFile(files, def.ShootSound);
            AddFile(files, def.ReloadSound);
            AddFile(files, def.ReloadStartSound);
            AddFile(files, def.ReloadInsertSound);
            AddFile(files, def.EmptySound);
            return files;
        }

        private static void AddFile(List<string> files, string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            for (int i = 0; i < files.Count; i++)
            {
                if (string.Equals(files[i], name, StringComparison.OrdinalIgnoreCase)) return;
            }
            files.Add(name);
        }

        internal static void PlayShot(WeaponDef def, Room room, Vector2 position)
        {
            AudioConfig cfg = RWConfig.Current.Audio;
            if (!cfg.Enabled || def == null) return;
            float volume = cfg.MasterVolume * cfg.ShotVolume * def.ShootVolume;
            // release: each weapon owns its own CC0 shoot clip (rifle_shoot.wav for the rifle);
            // the former 1.22x pistol re-pitch is gone. A small per-shot jitter remains for auto fire.
            float pitch = def.ShootPitch;
            if (def.ShootPitchJitter > 0f)
            {
                pitch += UnityEngine.Random.Range(-def.ShootPitchJitter, def.ShootPitchJitter);
            }
            if (PlayClip(def.ShootSound, volume, pitch)) return;
            if (cfg.FallbackToVanilla && room != null)
            {
                PlayVanilla(room, SoundID.Firecracker_Bang, position, volume, pitch);
            }
        }

        internal static void PlayReloadStart(WeaponDef def, Room room, Vector2 position, bool useStartSound)
        {
            AudioConfig cfg = RWConfig.Current.Audio;
            if (!cfg.Enabled || def == null) return;
            float volume = cfg.MasterVolume * cfg.ReloadVolume;
            string file = useStartSound ? def.ReloadStartSound : def.ReloadSound;
            if (PlayClip(file, volume, 1f)) return;
            if (cfg.FallbackToVanilla && room != null)
            {
                PlayVanilla(room, SoundID.Slugcat_Throw_Rock, position, volume, 1f);
            }
        }

        internal static void PlayReloadInsert(WeaponDef def, Room room, Vector2 position)
        {
            AudioConfig cfg = RWConfig.Current.Audio;
            if (!cfg.Enabled || def == null) return;
            float volume = cfg.MasterVolume * cfg.ReloadVolume;
            if (PlayClip(def.ReloadInsertSound, volume, 1f)) return;
            if (cfg.FallbackToVanilla && room != null)
            {
                PlayVanilla(room, SoundID.Slugcat_Throw_Rock, position, volume, 1f);
            }
        }

        internal static void PlayReloadEnd(WeaponDef def, Room room, Vector2 position)
        {
            AudioConfig cfg = RWConfig.Current.Audio;
            if (!cfg.Enabled || def == null) return;
            float volume = cfg.MasterVolume * cfg.ReloadVolume;
            if (PlayClip(def.ReloadSound, volume, 1f)) return;
            if (cfg.FallbackToVanilla && room != null)
            {
                PlayVanilla(room, SoundID.Slugcat_Throw_Rock, position, volume, 1f);
            }
        }

        internal static void PlayEmpty(WeaponDef def, Room room, Vector2 position)
        {
            AudioConfig cfg = RWConfig.Current.Audio;
            if (!cfg.Enabled || def == null) return;
            float volume = cfg.MasterVolume * cfg.EmptyVolume;
            if (PlayClip(def.EmptySound, volume, 1f)) return;
            if (cfg.FallbackToVanilla && room != null)
            {
                PlayVanilla(room, SoundID.Slugcat_Throw_Rock, position, volume, 1f);
            }
        }

        internal static void PlayHeal(Room room, Vector2 position)
        {
            AudioConfig cfg = RWConfig.Current.Audio;
            if (!cfg.Enabled || room == null) return;
            float volume = cfg.MasterVolume * cfg.HealVolume;
            // Heal has no dedicated WAV asset: use the verified vanilla HUD fill plops.
            PlayVanilla(room, SoundID.HUD_Food_Meter_Fill_Plop_A, position, volume, 0.95f);
            PlayVanilla(room, SoundID.HUD_Food_Meter_Fill_Plop_B, position, volume * 0.8f, 1.1f);
        }

        private static bool PlayClip(string fileName, float volume, float pitch)
        {
            if (string.IsNullOrEmpty(fileName) || volume <= 0f) return false;
            AudioClip clip = GetClip(fileName);
            if (clip == null) return false;
            AudioSource source = EnsureSource();
            if (source == null) return false;
            try
            {
                float safePitch = Mathf.Clamp(pitch, 0.4f, 2f);
                float safeVolume = SafePlayVolume(volume);
                source.pitch = safePitch;
                source.PlayOneShot(clip, safeVolume);
                if (PlayLogged.Add(fileName) && RWProtoPlugin.Log != null)
                {
                    // release: one compact line per clip on first playback (file, channels, rate,
                    // frames, the exact volume/pitch passed to PlayOneShot, and the source mount).
                    RWProtoPlugin.Log.LogInfo("[audio] first-play " + fileName
                        + " ch=" + clip.channels + " rate=" + clip.frequency + "Hz frames=" + clip.samples
                        + " volume=" + safeVolume.ToString("0.###", CultureInfo.InvariantCulture)
                        + " pitch=" + safePitch.ToString("0.###", CultureInfo.InvariantCulture)
                        + " source=root(AIGame2_RWProto_Audio,2D,noFilters,dontDestroyOnLoad)");
                }
                return true;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("audio-play", ex);
                return false;
            }
        }

        private static void PlayVanilla(Room room, SoundID sound, Vector2 position, float volume, float pitch)
        {
            try
            {
                room.PlaySound(sound, position, Mathf.Clamp01(volume), Mathf.Clamp(pitch, 0.4f, 2f));
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("audio-vanilla-fallback", ex);
            }
        }

        private static AudioSource EnsureSource()
        {
            if (_source != null) return _source;
            if (_sourceFailed || _shutdown) return null;
            try
            {
                GameObject go = new GameObject("AIGame2_RWProto_Audio");
                UnityEngine.Object.DontDestroyOnLoad(go);
                AudioSource source = go.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.loop = false;
                source.spatialBlend = 0f;
                source.volume = 1f;
                source.pitch = 1f;
                _source = source;
                return source;
            }
            catch (Exception ex)
            {
                _sourceFailed = true;
                RWProtoPlugin.LogErrorOnce("audio-source", ex);
                return null;
            }
        }

        internal static AudioClip GetClip(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return null;
            AudioClip clip;
            if (Clips.TryGetValue(fileName, out clip)) return clip;
            if (Failed.Contains(fileName)) return null;
            try
            {
                string path = PluginPaths.AssetFile(Path.Combine("audio", fileName));
                if (!File.Exists(path))
                {
                    Failed.Add(fileName);
                    if (RWProtoPlugin.Log != null)
                    {
                        RWProtoPlugin.Log.LogWarning("[audio] missing " + path + "; using vanilla SoundID fallback");
                    }
                    return null;
                }
                byte[] bytes = File.ReadAllBytes(path);
                string error;
                clip = DecodeWav(bytes, Path.GetFileNameWithoutExtension(fileName), out error);
                if (clip == null)
                {
                    Failed.Add(fileName);
                    if (RWProtoPlugin.Log != null)
                    {
                        RWProtoPlugin.Log.LogWarning("[audio] WAV decode failed (" + fileName + "): " + error
                            + "; using vanilla SoundID fallback");
                    }
                    return null;
                }
                Clips[fileName] = clip;
                if (RWProtoPlugin.Log != null)
                {
                    RWProtoPlugin.Log.LogInfo("[audio] lazy-loaded " + fileName + " (" + clip.samples + " frames, "
                        + clip.channels + "ch, " + clip.frequency + "Hz, 16-bit PCM)");
                }
                return clip;
            }
            catch (Exception ex)
            {
                Failed.Add(fileName);
                RWProtoPlugin.LogErrorOnce("audio-load", ex);
                return null;
            }
        }

        /// <summary>Pure managed RIFF parser for 16-bit PCM WAV (mono or stereo).</summary>
        internal static AudioClip DecodeWav(byte[] data, string name, out string error)
        {
            error = null;
            if (data == null || data.Length < 44)
            {
                error = "too short";
                return null;
            }
            if (!Tag(data, 0, "RIFF") || !Tag(data, 8, "WAVE"))
            {
                error = "not RIFF/WAVE";
                return null;
            }
            int formatTag = 0;
            int channels = 0;
            int sampleRate = 0;
            int bits = 0;
            int dataOffset = -1;
            int dataLength = 0;
            int pos = 12;
            while (pos + 8 <= data.Length)
            {
                int size = ReadInt32(data, pos + 4);
                int body = pos + 8;
                if (size < 0 || body > data.Length) break;
                switch (TagCode(data, pos))
                {
                    case "fmt ":
                        if (size >= 16 && body + 16 <= data.Length)
                        {
                            formatTag = ReadInt16(data, body);
                            channels = ReadInt16(data, body + 2);
                            sampleRate = ReadInt32(data, body + 4);
                            bits = ReadInt16(data, body + 14);
                        }
                        break;
                    case "data":
                        dataOffset = body;
                        dataLength = Math.Min(size, data.Length - body);
                        break;
                }
                if (dataOffset >= 0) break;
                pos = body + size + (size & 1);
            }
            if (formatTag != 1)
            {
                error = "unsupported WAV format tag " + formatTag + " (only PCM=1)";
                return null;
            }
            if (bits != 16)
            {
                error = "unsupported bit depth " + bits + " (only 16-bit)";
                return null;
            }
            if (channels < 1 || channels > 2)
            {
                error = "unsupported channel count " + channels;
                return null;
            }
            if (sampleRate <= 0 || dataOffset < 0 || dataLength < 2)
            {
                error = "missing fmt/data chunk";
                return null;
            }

            int frameCount = dataLength / (2 * channels);
            if (frameCount <= 0)
            {
                error = "no samples";
                return null;
            }
            float[] samples = new float[frameCount * channels];
            for (int i = 0; i < samples.Length; i++)
            {
                int value = ReadInt16(data, dataOffset + i * 2);
                samples[i] = value / 32768f;
            }
            AudioClip clip = AudioClip.Create(name, frameCount, channels, sampleRate, false);
            if (clip == null)
            {
                error = "AudioClip.Create returned null";
                return null;
            }
            if (!clip.SetData(samples, 0))
            {
                error = "AudioClip.SetData failed";
                return null;
            }
            return clip;
        }

        private static bool Tag(byte[] data, int offset, string expected)
        {
            return TagCode(data, offset) == expected;
        }

        private static string TagCode(byte[] data, int offset)
        {
            if (offset < 0 || offset + 4 > data.Length) return null;
            StringBuilder sb = new StringBuilder(4);
            for (int i = 0; i < 4; i++) sb.Append((char)data[offset + i]);
            return sb.ToString();
        }

        private static int ReadInt16(byte[] data, int offset)
        {
            return (short)(data[offset] | (data[offset + 1] << 8));
        }

        private static int ReadInt32(byte[] data, int offset)
        {
            return data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24);
        }
    }
}
