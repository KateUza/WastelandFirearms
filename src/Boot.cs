using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using BepInEx;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release: single source of truth for runtime paths. The DLL and its read-only assets stay in
    /// the Remix package, while user-editable tuning lives outside the package so Workshop updates
    /// cannot erase it. Production resolves &lt;Rain World&gt;\BepInEx\config\&lt;mod id&gt; first.
    /// </summary>
    internal static class PluginPaths
    {
        private static string _pluginDirectory;
        private static string _pluginDirectoryOverride;
        private static string _userConfigDirectory;
        private static string _userConfigDirectoryOverride;

        /// <summary>Test seam for the second-priority Unity persistentDataPath lookup.</summary>
        internal static Func<string> PersistentDataPathProvider = ReadPersistentDataPath;

        internal static string PluginDirectory
        {
            get
            {
                if (!string.IsNullOrEmpty(_pluginDirectoryOverride)) return _pluginDirectoryOverride;
                if (_pluginDirectory == null)
                {
                    // Every runtime asset (assets/..., default template) is resolved relative to
                    // the loaded assembly, never a hard-coded BepInEx\plugins path.
                    string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                    if (string.IsNullOrEmpty(dir))
                    {
                        dir = AppDomain.CurrentDomain.BaseDirectory;
                    }
                    _pluginDirectory = dir;
                }
                return _pluginDirectory;
            }
        }

        internal static string UserConfigDirectory
        {
            get
            {
                if (!string.IsNullOrEmpty(_userConfigDirectoryOverride))
                {
                    return _userConfigDirectoryOverride;
                }
                if (_userConfigDirectory == null)
                {
                    _userConfigDirectory = ResolveUserConfigDirectory();
                }
                return _userConfigDirectory;
            }
        }

        internal static string ConfigFile
        {
            get { return Path.Combine(UserConfigDirectory, "rw_tuning.json"); }
        }

        internal static string UserBackupFile
        {
            get { return Path.Combine(UserConfigDirectory, "rw_tuning.json.user.bak"); }
        }

        /// <summary>Pre-migration location inside the mod package. Only read by first-run migration.</summary>
        internal static string LegacyConfigFile
        {
            get { return Path.Combine(PluginDirectory, "rw_tuning.json"); }
        }

        internal static string LegacyUserBackupFile
        {
            get { return Path.Combine(PluginDirectory, "rw_tuning.json.user.bak"); }
        }

        /// <summary>Read-only default template shipped inside the mod package.</summary>
        internal static string DefaultTemplateFile
        {
            get { return Path.Combine(PluginDirectory, "rw_tuning.default.json"); }
        }

        internal static string AssetsDirectory
        {
            get { return Path.Combine(PluginDirectory, "assets"); }
        }

        internal static string AssetFile(string relative)
        {
            return Path.Combine(AssetsDirectory, relative);
        }

        /// <summary>Test-only injection point for the user config directory (null clears it).</summary>
        internal static string UserConfigDirectoryOverride
        {
            get { return _userConfigDirectoryOverride; }
            set
            {
                _userConfigDirectoryOverride = value;
                _userConfigDirectory = null;
            }
        }

        /// <summary>Test-only injection point for the plugin package directory (null clears it).</summary>
        internal static string PluginDirectoryOverride
        {
            get { return _pluginDirectoryOverride; }
            set
            {
                _pluginDirectoryOverride = value;
                _pluginDirectory = null;
            }
        }

        internal static void ResetTestOverrides()
        {
            _pluginDirectoryOverride = null;
            _userConfigDirectoryOverride = null;
            _pluginDirectory = null;
            _userConfigDirectory = null;
        }

        private static string ResolveUserConfigDirectory()
        {
            string reason;
            try
            {
                string configRoot = BepInEx.Paths.ConfigPath;
                if (!string.IsNullOrEmpty(configRoot))
                {
                    string candidate = Path.Combine(configRoot, ModIdentity.ModId);
                    if (TryPrepareDirectory(candidate, out reason))
                    {
                        return candidate;
                    }
                    RWProtoPlugin.WarnLog("[config] BepInEx config directory unavailable at " + candidate
                        + " (" + reason + "); trying persistentDataPath");
                }
                else
                {
                    RWProtoPlugin.WarnLog("[config] BepInEx config directory is not available; trying persistentDataPath");
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.WarnLog("[config] BepInEx config directory lookup failed: " + ex.Message);
            }

            try
            {
                string persistent = PersistentDataPathProvider == null
                    ? null
                    : PersistentDataPathProvider();
                if (!string.IsNullOrEmpty(persistent))
                {
                    string candidate = Path.Combine(persistent, "ModConfigs", ModIdentity.ModId);
                    if (TryPrepareDirectory(candidate, out reason))
                    {
                        return candidate;
                    }
                    RWProtoPlugin.WarnLog("[config] persistentDataPath config directory unavailable at " + candidate
                        + " (" + reason + "); falling back to the mod directory");
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.WarnLog("[config] persistentDataPath lookup failed: " + ex.Message);
            }

            RWProtoPlugin.WarnLog("[config] no writable external config directory; falling back to "
                + PluginDirectory);
            return PluginDirectory;
        }

        private static string ReadPersistentDataPath()
        {
            return Application.persistentDataPath;
        }

        private static bool TryPrepareDirectory(string directory, out string reason)
        {
            reason = null;
            if (string.IsNullOrEmpty(directory))
            {
                reason = "empty path";
                return false;
            }
            try
            {
                Directory.CreateDirectory(directory);
                string probe = Path.Combine(directory, ".write_probe_" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, string.Empty);
                File.Delete(probe);
                return true;
            }
            catch (Exception ex)
            {
                reason = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }
    }

    /// <summary>
    /// release boot evidence. Four one-shot milestones with millisecond wall-clock + elapsed stamps:
    /// Awake, first Plugin.Update, first valid in-game room, and lazy texture/WAV load completion.
    /// </summary>
    internal static class BootLog
    {
        private static readonly DateTime Start = DateTime.Now;
        private static bool _awakeLogged;
        private static bool _firstUpdateLogged;
        private static bool _firstRoomLogged;
        private static bool _assetsLogged;

        internal static bool AwakeLogged { get { return _awakeLogged; } }
        internal static bool FirstUpdateLogged { get { return _firstUpdateLogged; } }
        internal static bool FirstRoomLogged { get { return _firstRoomLogged; } }
        internal static bool AssetsLogged { get { return _assetsLogged; } }

        internal static string Stamp()
        {
            DateTime now = DateTime.Now;
            double elapsed = (now - Start).TotalMilliseconds;
            return now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)
                + " +" + elapsed.ToString("0", CultureInfo.InvariantCulture) + "ms";
        }

        internal static void Awake(string detail)
        {
            if (_awakeLogged) return;
            _awakeLogged = true;
            Info("awake " + detail);
        }

        internal static void FirstUpdate(string mainLoopName, bool gameplayActive)
        {
            if (_firstUpdateLogged) return;
            _firstUpdateLogged = true;
            Info("first_update mainLoop=" + (mainLoopName ?? "null")
                + " gameplay=" + (gameplayActive ? "on" : "off")
                + " action=" + (gameplayActive ? "effects" : "idle"));
        }

        internal static void FirstRoom(string roomName, string gameType)
        {
            if (_firstRoomLogged) return;
            _firstRoomLogged = true;
            Info("first_room_ready room=" + (roomName ?? "?")
                + " game=" + (gameType ?? "?")
                + " deferredAssets=textures+wav");
        }

        internal static void AssetsLoaded(string detail)
        {
            if (_assetsLogged) return;
            _assetsLogged = true;
            Info("assets_lazy_loaded " + detail);
        }

        private static void Info(string message)
        {
            if (RWProtoPlugin.Log != null)
            {
                RWProtoPlugin.Log.LogInfo("[boot] " + Stamp() + " " + message);
            }
        }
    }
}
