using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

namespace AIGame2.RWProto
{
    internal sealed class ConfigTransferResult
    {
        internal bool Ok;
        internal string Message;
    }

    /// <summary>
    /// release: every config migration / backup / export-import / share-code operation lives here so
    /// RWConfig.cs and RemixOptions.cs stay focused on loading and UI. All methods are defensive:
    /// failures are returned as messages and logged, never thrown into the game loop, and no modal
    /// dialog is ever opened.
    /// </summary>
    internal static class ConfigTransfer
    {
        internal const string ShareCodePrefix = "RWPROTO1:";
        internal const int MaxShareCodeBytes = 512 * 1024;
        internal const string ExportLatestFileName = "rw_tuning_export_latest.json";
        private const string TimestampFormat = "yyyyMMdd_HHmmss";

        /// <summary>Documents\&lt;track&gt;, falling back to &lt;plugin&gt;\backups if unavailable.</summary>
        internal static string BackupDirectory
        {
            get
            {
                try
                {
                    string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                    if (!string.IsNullOrEmpty(documents))
                    {
                        return Path.Combine(documents, ModIdentity.BackupFolderName);
                    }
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.WarnLog("[remix-config] Documents folder unavailable: " + ex.Message);
                }
                return Path.Combine(PluginPaths.PluginDirectory, "backups");
            }
        }

        // ------------------------------------------------------------------ startup migration

        /// <summary>
        /// release: ensures a runtime config exists before Plugin.Awake reads or generates it.
        /// If the new external file is absent, a legacy plugins\rw_tuning.json is copied with an
        /// atomic write and left in place; the legacy .user.bak rides along. A truly fresh install
        /// is seeded from the packaged default template, then from RWConfig.DefaultJson.
        /// Existing config files are never overwritten. Returns true when a usable file exists.
        /// </summary>
        internal static bool MigrateLegacyConfigIfNeeded()
        {
            string target = PluginPaths.ConfigFile;
            string legacy = PluginPaths.LegacyConfigFile;
            bool migrated = false;

            try
            {
                if (!File.Exists(target) && File.Exists(legacy) && !SamePath(target, legacy))
                {
                    string error;
                    string legacyJson = File.ReadAllText(legacy);
                    if (WriteTextAtomic(target, legacyJson, out error))
                    {
                        migrated = true;
                        RWProtoPlugin.InfoLog("[config] migrated legacy config from " + legacy + " to " + target);
                        CopyLegacyUserBackup();
                    }
                    else
                    {
                        RWProtoPlugin.WarnLog("[config] legacy config migration failed: " + error
                            + "; trying the default template");
                    }
                }

                if (!File.Exists(target))
                {
                    string error;
                    string defaults = ReadDefaultTemplate();
                    if (!WriteTextAtomic(target, defaults, out error))
                    {
                        RWProtoPlugin.WarnLog("[config] default config write failed: " + error
                            + "; retrying with RWConfig.DefaultJson");
                        RWConfig.WriteDefault(target);
                    }
                    if (File.Exists(target))
                    {
                        RWProtoPlugin.InfoLog("[config] created default config at " + target);
                    }
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.WarnLog("[config] startup config preparation failed: " + ex.Message);
            }

            bool exists = File.Exists(target);
            if (migrated && !exists)
            {
                RWProtoPlugin.WarnLog("[config] migration did not produce " + target);
            }
            return exists;
        }

        private static string ReadDefaultTemplate()
        {
            try
            {
                if (File.Exists(PluginPaths.DefaultTemplateFile))
                {
                    string text = File.ReadAllText(PluginPaths.DefaultTemplateFile);
                    if (!string.IsNullOrEmpty(text)) return text;
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.WarnLog("[config] default template unreadable: " + ex.Message);
            }
            return RWConfig.DefaultJson;
        }

        private static void CopyLegacyUserBackup()
        {
            if (!File.Exists(PluginPaths.LegacyUserBackupFile) || File.Exists(PluginPaths.UserBackupFile))
            {
                return;
            }
            try
            {
                string error;
                string backup = File.ReadAllText(PluginPaths.LegacyUserBackupFile);
                if (!WriteTextAtomic(PluginPaths.UserBackupFile, backup, out error))
                {
                    RWProtoPlugin.WarnLog("[config] legacy user backup copy failed: " + error);
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.WarnLog("[config] legacy user backup copy failed: " + ex.Message);
            }
        }

        private static bool SamePath(string a, string b)
        {
            try
            {
                return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Adds only the top-level sections and scalar fields that exist in RWConfig.DefaultJson but
        /// are missing from the user's file. Existing sections, fields, values and JSON formatting
        /// are left byte-for-byte intact. A backup is written to
        /// &lt;configPath&gt;.pre_migrate.bak before the validated result replaces the file.
        /// </summary>
        internal static int BackfillMissingDefaults(string configPath)
        {
            if (string.IsNullOrEmpty(configPath) || !File.Exists(configPath)) return 0;
            try
            {
                string original = File.ReadAllText(configPath);
                string merged;
                int added;
                string error;
                if (!TryBackfillJson(original, out merged, out added, out error))
                {
                    RWProtoPlugin.WarnLog("[config] backfill skipped: " + (error ?? "unknown"));
                    return 0;
                }
                // release: one-time, exact-old-default weapon audio migration. It only touches the
                // pre-1.6.3 rifle/pistol/shotgun defaults, so user-customised names or pitches are
                // never overwritten. Keeping the return value as the number of missing fields
                // preserves the historical contract of this method; the migration is logged.
                string audioMigrated;
                int audioChanges;
                string audioError;
                if (TryMigrateLegacyWeaponAudio(merged, out audioMigrated, out audioChanges, out audioError))
                {
                    merged = audioMigrated;
                }
                else
                {
                    audioChanges = 0;
                    RWProtoPlugin.WarnLog("[config] weapon-audio migration skipped: "
                        + (audioError ?? "unknown"));
                }
                if (added <= 0 && audioChanges <= 0) return 0;

                string validationError;
                if (!ValidateConfigText(merged, out validationError))
                {
                    RWProtoPlugin.WarnLog("[config] backfill validation failed; original kept: "
                        + (validationError ?? "unknown"));
                    return 0;
                }

                string backupPath = configPath + ".pre_migrate.bak";
                try
                {
                    File.Copy(configPath, backupPath, true);
                }
                catch (Exception ex)
                {
                    RWProtoPlugin.WarnLog("[config] backfill backup failed; original kept: " + ex.Message);
                    return 0;
                }

                string writeError;
                if (!WriteTextAtomic(configPath, merged, out writeError))
                {
                    RWProtoPlugin.WarnLog("[config] backfill write failed; original kept: "
                        + (writeError ?? "unknown"));
                    return 0;
                }
                RWProtoPlugin.InfoLog("[config] backfilled " + added + " missing fields"
                    + (audioChanges > 0
                        ? "; migrated " + audioChanges + " legacy weapon-audio fields (release)"
                        : ""));
                return added;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.WarnLog("[config] backfill failed; original kept: " + ex.Message);
                return 0;
            }
        }

        /// <summary>
        /// release: precise one-time migration of the pre-1.6.3 weapon audio defaults.
        /// Only the exact old defaults are changed; any user-customised sound name or pitch is
        /// preserved byte-for-byte. The rest of the JSON formatting is ignored by the matcher
        /// and left intact because only the matched value spans are replaced.
        ///   rifle: pistol_shoot.wav + pitch ~1.22 -> rifle_shoot.wav + 1.0
        ///   rifle: pistol_reload.wav              -> rifle_reload.wav
        ///   pistol: pitch ~0.94 -> 1.0; shotgun: pitch ~0.92 -> 1.0
        /// When the old flat jitter (0.0) is still in place it becomes 0.03; a custom jitter
        /// (for example 0.05) is never touched. Running the migration twice is a no-op.
        /// </summary>
        internal static bool TryMigrateLegacyWeaponAudio(
            string json, out string migrated, out int changed, out string error)
        {
            migrated = json;
            changed = 0;
            error = null;
            if (string.IsNullOrEmpty(json)) return true;

            int rootStart;
            int rootEnd;
            List<JsonMember> rootMembers;
            if (!ReadRootObject(json, out rootStart, out rootEnd, out rootMembers, out error)) return false;

            JsonMember weaponsMember = null;
            for (int i = 0; i < rootMembers.Count; i++)
            {
                JsonMember member = rootMembers[i];
                if (member.IsObject && string.Equals(member.Name, "weapons", StringComparison.Ordinal))
                {
                    weaponsMember = member;
                    break;
                }
            }
            if (weaponsMember == null) return true;

            List<JsonMember> weaponsMembers;
            if (!ReadMembers(json, weaponsMember.ValueStart, weaponsMember.ValueEnd - 1,
                out weaponsMembers, out error)) return false;
            JsonMember entriesMember = null;
            for (int i = 0; i < weaponsMembers.Count; i++)
            {
                if (weaponsMembers[i].IsContainer
                    && string.Equals(weaponsMembers[i].Name, "entries", StringComparison.Ordinal))
                {
                    entriesMember = weaponsMembers[i];
                    break;
                }
            }
            if (entriesMember == null) return true;

            List<JsonMember> items;
            if (!ReadArrayItems(json, entriesMember.ValueStart, out items, out error)) return false;

            List<TextReplacement> replacements = new List<TextReplacement>();
            for (int i = 0; i < items.Count; i++)
            {
                JsonMember item = items[i];
                if (!item.IsObject) continue;
                List<JsonMember> fields;
                if (!ReadMembers(json, item.ValueStart, item.ValueEnd - 1, out fields, out error)) return false;
                Dictionary<string, JsonMember> map = new Dictionary<string, JsonMember>(StringComparer.Ordinal);
                for (int k = 0; k < fields.Count; k++) map[fields[k].Name] = fields[k];

                JsonMember idMember;
                string id = map.TryGetValue("id", out idMember) ? JsonStringValue(idMember) : null;
                if (string.IsNullOrEmpty(id)) continue;

                JsonMember pitchMember;
                if (!map.TryGetValue("shootPitch", out pitchMember))
                {
                    map.TryGetValue("shotPitch", out pitchMember);
                }
                double pitch = 0.0;
                bool hasPitch = pitchMember != null && TryJsonDouble(pitchMember, out pitch);

                if (string.Equals(id, "pistol", StringComparison.OrdinalIgnoreCase)
                    && hasPitch && Math.Abs(pitch - 0.94) < 0.005)
                {
                    AddReplacement(replacements, pitchMember, "1.0");
                    AddFlatJitterMigration(replacements, map);
                }
                else if (string.Equals(id, "shotgun", StringComparison.OrdinalIgnoreCase)
                    && hasPitch && Math.Abs(pitch - 0.92) < 0.005)
                {
                    AddReplacement(replacements, pitchMember, "1.0");
                    AddFlatJitterMigration(replacements, map);
                }
                else if (string.Equals(id, "rifle", StringComparison.OrdinalIgnoreCase))
                {
                    JsonMember shootMember;
                    string shootName = null;
                    bool hasShoot = map.TryGetValue("shootSound", out shootMember)
                        && (shootName = JsonStringValue(shootMember)) != null;
                    if (hasShoot
                        && string.Equals(shootName, "pistol_shoot.wav", StringComparison.OrdinalIgnoreCase)
                        && hasPitch && Math.Abs(pitch - 1.22) < 0.005)
                    {
                        AddReplacement(replacements, shootMember, Quote("rifle_shoot.wav"));
                        AddReplacement(replacements, pitchMember, "1.0");
                    }

                    JsonMember reloadMember;
                    string reloadName = null;
                    if (map.TryGetValue("reloadSound", out reloadMember)
                        && (reloadName = JsonStringValue(reloadMember)) != null
                        && string.Equals(reloadName, "pistol_reload.wav", StringComparison.OrdinalIgnoreCase))
                    {
                        AddReplacement(replacements, reloadMember, Quote("rifle_reload.wav"));
                    }
                }
            }

            if (replacements.Count == 0) return true;
            replacements.Sort((a, b) => b.Start.CompareTo(a.Start));
            string working = json;
            int nextStart = int.MaxValue;
            for (int i = 0; i < replacements.Count; i++)
            {
                TextReplacement replacement = replacements[i];
                if (replacement.Start < 0 || replacement.Start + replacement.Length > working.Length
                    || replacement.Start + replacement.Length > nextStart)
                {
                    error = "overlapping or invalid legacy weapon-audio replacement";
                    return false;
                }
                working = working.Substring(0, replacement.Start) + replacement.Text
                    + working.Substring(replacement.Start + replacement.Length);
                nextStart = replacement.Start;
            }
            migrated = working;
            changed = replacements.Count;
            return true;
        }

        private static void AddFlatJitterMigration(
            List<TextReplacement> replacements, Dictionary<string, JsonMember> map)
        {
            JsonMember jitterMember;
            double jitter;
            if (map.TryGetValue("shootPitchJitter", out jitterMember)
                && TryJsonDouble(jitterMember, out jitter)
                && Math.Abs(jitter) < 1e-7)
            {
                AddReplacement(replacements, jitterMember, "0.03");
            }
        }

        private static void AddReplacement(
            List<TextReplacement> replacements, JsonMember member, string valueRaw)
        {
            if (member == null) return;
            replacements.Add(new TextReplacement
            {
                Start = member.ValueStart,
                Length = member.ValueEnd - member.ValueStart,
                Text = valueRaw
            });
        }

        private static string JsonStringValue(JsonMember member)
        {
            if (member == null || string.IsNullOrEmpty(member.ValueRaw) || member.ValueRaw[0] != '"')
            {
                return null;
            }
            try
            {
                return global::Json.Deserialize(member.ValueRaw) as string;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool TryJsonDouble(JsonMember member, out double value)
        {
            value = 0.0;
            if (member == null) return false;
            return double.TryParse(member.ValueRaw.Trim(), NumberStyles.Float,
                CultureInfo.InvariantCulture, out value);
        }

        /// <summary>Pure text merge used by BackfillMissingDefaults and by the self-test.</summary>
        internal static bool TryBackfillJson(string json, out string merged, out int added, out string error)
        {
            merged = json;
            added = 0;
            error = null;
            if (string.IsNullOrEmpty(json))
            {
                error = "configuration text is empty";
                return false;
            }
            Dictionary<string, object> root = ParseRootObject(json, out error);
            if (root == null) return false;

            List<DefaultSection> defaults = ParseDefaults(out error);
            if (defaults == null || defaults.Count == 0)
            {
                if (string.IsNullOrEmpty(error)) error = "default configuration has no sections";
                return false;
            }

            string working = json;
            int count = 0;
            // Each pass inserts exactly one missing member and re-parses, so offsets never drift.
            for (int guard = 0; guard < 10000; guard++)
            {
                Dictionary<string, object> current = ParseRootObject(working, out error);
                if (current == null) return false;

                int rootStart;
                int rootEnd;
                List<JsonMember> rootMembers;
                if (!ReadRootObject(working, out rootStart, out rootEnd, out rootMembers, out error)) return false;

                bool inserted = false;
                // 1) whole top-level sections missing from an older config
                for (int i = 0; i < defaults.Count; i++)
                {
                    DefaultSection section = defaults[i];
                    if (current.ContainsKey(section.Name)) continue;
                    string next = InsertMember(working, rootStart, rootEnd, rootMembers,
                        section.Name, section.ValueRaw);
                    if (next == null)
                    {
                        error = "could not insert section " + section.Name;
                        return false;
                    }
                    working = next;
                    count++;
                    inserted = true;
                    break;
                }
                if (inserted) continue;

                // 2) scalar fields newly added to a section that already exists
                for (int i = 0; i < defaults.Count; i++)
                {
                    DefaultSection section = defaults[i];
                    object sectionValue;
                    if (!current.TryGetValue(section.Name, out sectionValue)) continue;
                    Dictionary<string, object> userSection = sectionValue as Dictionary<string, object>;
                    if (userSection == null) continue;
                    for (int k = 0; k < section.Scalars.Count; k++)
                    {
                        JsonMember scalar = section.Scalars[k];
                        if (userSection.ContainsKey(scalar.Name)) continue;
                        int sectionStart;
                        int sectionEnd;
                        List<JsonMember> sectionMembers;
                        if (!TryFindTopLevelObject(working, section.Name, out sectionStart, out sectionEnd,
                            out sectionMembers, out error))
                        {
                            return false;
                        }
                        string next = InsertMember(working, sectionStart, sectionEnd, sectionMembers,
                            scalar.Name, scalar.ValueRaw);
                        if (next == null)
                        {
                            error = "could not insert field " + section.Name + "." + scalar.Name;
                            return false;
                        }
                        working = next;
                        count++;
                        inserted = true;
                        break;
                    }
                    if (inserted) break;
                }
                if (!inserted) break;
            }
            merged = working;
            added = count;
            return true;
        }

        // ------------------------------------------------------------------ validation

        internal static bool ValidateConfigText(string json, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(json) || json.Trim().Length == 0)
            {
                error = "configuration text is empty";
                return false;
            }
            Dictionary<string, object> root = ParseRootObject(json, out error);
            if (root == null) return false;

            HashSet<string> known = KnownSections();
            bool hasKnownSection = false;
            foreach (KeyValuePair<string, object> pair in root)
            {
                if (known.Contains(pair.Key) && pair.Value is Dictionary<string, object>)
                {
                    hasKnownSection = true;
                    break;
                }
            }
            if (!hasKnownSection)
            {
                error = "no valid config section found";
                return false;
            }

            // Requirement: validate through the game's own Json.Deserialize + RWConfig.Load.
            string tempPath = Path.Combine(Path.GetTempPath(),
                ModIdentity.ModId + "_validate_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(tempPath, json, new UTF8Encoding(false));
                string loadError;
                RWConfig config = RWConfig.Load(tempPath, out loadError);
                if (config == null)
                {
                    error = "config load failed: " + (loadError ?? "unknown");
                    return false;
                }
                if (!string.IsNullOrEmpty(loadError))
                {
                    error = "config load error: " + loadError;
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ModText.Format("cfg.validation.failed", ex.Message);
                return false;
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath)) File.Delete(tempPath);
                }
                catch
                {
                }
            }
        }

        // ------------------------------------------------------------------ local file backup

        internal static ConfigTransferResult ExportLocalBackup()
        {
            try
            {
                string json = ReadConfigText();
                if (json == null) return Fail(ModText.Get("cfg.not_found"));
                string error;
                if (!ValidateConfigText(json, out error)) return Fail(ModText.Format("cfg.current_invalid", error));
                string directory = BackupDirectory;
                Directory.CreateDirectory(directory);
                string latest = Path.Combine(directory, ExportLatestFileName);
                string stamped = Path.Combine(directory,
                    "rw_tuning_" + DateTime.Now.ToString(TimestampFormat, CultureInfo.InvariantCulture) + ".json");
                string writeError;
                if (!WriteTextAtomic(latest, json, out writeError)) return Fail(ModText.Format("cfg.export.failed", writeError));
                if (!WriteTextAtomic(stamped, json, out writeError)) return Fail(ModText.Format("cfg.export.failed", writeError));
                return Ok(ModText.Format("cfg.export.ok", latest));
            }
            catch (Exception ex)
            {
                return Fail(ModText.Format("cfg.export.failed", ex.Message));
            }
        }

        internal static ConfigTransferResult ImportLocalBackup()
        {
            try
            {
                string latest = Path.Combine(BackupDirectory, ExportLatestFileName);
                if (!File.Exists(latest)) return Fail(ModText.Get("cfg.import.none"));
                string json = File.ReadAllText(latest);
                return ApplyConfigJson(json, ModText.Get("cfg.label.backup"), ".before_import.bak");
            }
            catch (Exception ex)
            {
                return Fail(ModText.Format("cfg.import.failed", ex.Message));
            }
        }

        internal static ConfigTransferResult OpenBackupFolder()
        {
            try
            {
                string directory = BackupDirectory;
                Directory.CreateDirectory(directory);
                Process.Start("explorer.exe", directory);
                return Ok(ModText.Format("cfg.open.ok", directory));
            }
            catch (Exception ex)
            {
                return Fail(ModText.Format("cfg.open.failed", ex.Message));
            }
        }

        // ------------------------------------------------------------------ clipboard share code

        internal static string EncodeShareCode(string json)
        {
            try
            {
                if (string.IsNullOrEmpty(json)) return null;
                byte[] raw = new UTF8Encoding(false).GetBytes(json);
                using (MemoryStream output = new MemoryStream())
                {
                    using (GZipStream gzip = new GZipStream(output, CompressionMode.Compress))
                    {
                        gzip.Write(raw, 0, raw.Length);
                    }
                    return ShareCodePrefix + Convert.ToBase64String(output.ToArray());
                }
            }
            catch (Exception ex)
            {
                RWProtoPlugin.WarnLog("[remix-config] share-code encode failed: " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// Accepts either a compact RWPROTO1: code or raw JSON whose first non-space character
        /// is '{'. GZip expansion is capped at MaxShareCodeBytes to reject compression bombs.
        /// </summary>
        internal static bool DecodeShareCodeOrJson(string text, out string json, out string error)
        {
            json = null;
            error = null;
            if (text == null)
            {
                error = ModText.Get("cfg.clipboard.empty");
                return false;
            }
            string trimmed = text.Trim();
            if (trimmed.Length > 0 && trimmed[0] == '\uFEFF') trimmed = trimmed.Substring(1).Trim();
            if (trimmed.Length == 0)
            {
                error = ModText.Get("cfg.clipboard.empty");
                return false;
            }
            if (trimmed.StartsWith(ShareCodePrefix, StringComparison.Ordinal))
            {
                string payload = trimmed.Substring(ShareCodePrefix.Length).Trim();
                if (payload.Length == 0)
                {
                    error = ModText.Get("cfg.share.no_data");
                    return false;
                }
                try
                {
                    byte[] compressed = Convert.FromBase64String(payload);
                    if (compressed.Length > MaxShareCodeBytes)
                    {
                        error = ModText.Get("cfg.share.too_large");
                        return false;
                    }
                    using (MemoryStream input = new MemoryStream(compressed))
                    using (GZipStream gzip = new GZipStream(input, CompressionMode.Decompress))
                    using (MemoryStream output = new MemoryStream())
                    {
                        byte[] buffer = new byte[8192];
                        int total = 0;
                        while (true)
                        {
                            int read = gzip.Read(buffer, 0, buffer.Length);
                            if (read <= 0) break;
                            total += read;
                            if (total > MaxShareCodeBytes)
                            {
                                error = ModText.Get("cfg.share.expand_limit");
                                return false;
                            }
                            output.Write(buffer, 0, read);
                        }
                        json = new UTF8Encoding(false).GetString(output.ToArray());
                    }
                    if (string.IsNullOrEmpty(json) || json.Trim().Length == 0)
                    {
                        error = ModText.Get("cfg.share.empty");
                        return false;
                    }
                    return true;
                }
                catch (Exception ex)
                {
                    error = ModText.Format("cfg.share.invalid", ex.Message);
                    return false;
                }
            }
            if (trimmed.StartsWith("{", StringComparison.Ordinal))
            {
                json = trimmed;
                return true;
            }
            error = ModText.Get("cfg.clipboard.invalid");
            return false;
        }

        internal static ConfigTransferResult CopyShareCode()
        {
            try
            {
                string json = ReadConfigText();
                if (json == null) return Fail(ModText.Get("cfg.not_found"));
                string error;
                if (!ValidateConfigText(json, out error)) return Fail(ModText.Format("cfg.current_invalid", error));
                string code = EncodeShareCode(json);
                if (code == null) return Fail(ModText.Get("cfg.encode.failed"));
                GUIUtility.systemCopyBuffer = code;
                return Ok(ModText.Format("cfg.copy.ok", code.Length));
            }
            catch (Exception ex)
            {
                return Fail(ModText.Format("cfg.copy.failed", ex.Message));
            }
        }

        internal static ConfigTransferResult ImportFromClipboard()
        {
            try
            {
                string text = GUIUtility.systemCopyBuffer;
                string json;
                string error;
                if (!DecodeShareCodeOrJson(text, out json, out error)) return Fail(error);
                return ApplyConfigJson(json, ModText.Get("cfg.label.clipboard"), ".before_import.bak");
            }
            catch (Exception ex)
            {
                return Fail(ModText.Format("cfg.clipboard.failed", ex.Message));
            }
        }

        // ------------------------------------------------------------------ recovery / reset

        internal static ConfigTransferResult RestorePreUpgradeBackup()
        {
            try
            {
                string backup = PluginPaths.UserBackupFile;
                if (!File.Exists(backup)) return Fail(ModText.Get("cfg.restore.none"));
                string json = File.ReadAllText(backup);
                return ApplyConfigJson(json, ModText.Get("cfg.label.preupgrade"), ".before_restore.bak");
            }
            catch (Exception ex)
            {
                return Fail(ModText.Format("cfg.restore.failed", ex.Message));
            }
        }

        internal static ConfigTransferResult ResetToDefaults()
        {
            try
            {
                string error;
                if (!ValidateConfigText(RWConfig.DefaultJson, out error))
                {
                    return Fail(ModText.Format("cfg.default.invalid", error));
                }
                string path = PluginPaths.ConfigFile;
                if (File.Exists(path))
                {
                    try
                    {
                        File.Copy(path, path + ".before_reset.bak", true);
                    }
                    catch (Exception ex)
                    {
                        return Fail(ModText.Format("cfg.apply.backup_failed", ex.Message));
                    }
                }
                string writeError;
                if (!WriteTextAtomic(path, RWConfig.DefaultJson, out writeError))
                {
                    return Fail(ModText.Format("cfg.apply.write_failed", writeError));
                }
                return Ok(ModText.Get("cfg.reset.ok"));
            }
            catch (Exception ex)
            {
                return Fail(ModText.Format("cfg.reset.failed", ex.Message));
            }
        }

        // ------------------------------------------------------------------ shared apply path

        private static ConfigTransferResult ApplyConfigJson(string json, string label, string backupSuffix)
        {
            string error;
            if (!ValidateConfigText(json, out error)) return Fail(ModText.Format("cfg.apply.rejected", label, error));
            int added;
            string merged;
            if (!TryBackfillJson(json, out merged, out added, out error))
            {
                return Fail(ModText.Format("cfg.apply.rejected", label, error));
            }
            if (!ValidateConfigText(merged, out error)) return Fail(ModText.Format("cfg.apply.rejected", label, error));

            string path = PluginPaths.ConfigFile;
            string backupPath = path + backupSuffix;
            try
            {
                if (File.Exists(path)) File.Copy(path, backupPath, true);
            }
            catch (Exception ex)
            {
                return Fail(ModText.Format("cfg.apply.backup_failed", ex.Message));
            }
            string writeError;
            if (!WriteTextAtomic(path, merged, out writeError))
            {
                return Fail(ModText.Format("cfg.apply.write_failed", writeError));
            }
            string message = ModText.Format("cfg.apply.imported", label,
                added > 0 ? ModText.Format("cfg.apply.filled", added) : string.Empty,
                Path.GetFileName(backupPath));
            return Ok(message);
        }

        private static string ReadConfigText()
        {
            string path = PluginPaths.ConfigFile;
            if (!File.Exists(path)) return null;
            return File.ReadAllText(path);
        }

        internal static bool WriteTextAtomic(string path, string text, out string error)
        {
            error = null;
            string temp = path + ".tmp";
            try
            {
                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                if (!File.Exists(path))
                {
                    File.Move(temp, path);
                    return true;
                }
                try
                {
                    File.Replace(temp, path, null);
                    return true;
                }
                catch
                {
                    File.Copy(temp, path, true);
                    try
                    {
                        File.Delete(temp);
                    }
                    catch
                    {
                    }
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                try
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
                catch
                {
                }
                return false;
            }
        }

        private static ConfigTransferResult Ok(string message)
        {
            RWProtoPlugin.InfoLog("[remix-config] " + message);
            return new ConfigTransferResult { Ok = true, Message = message };
        }

        private static ConfigTransferResult Fail(string message)
        {
            RWProtoPlugin.WarnLog("[remix-config] " + message);
            return new ConfigTransferResult { Ok = false, Message = message };
        }

        // ------------------------------------------------------------------ text-level JSON helpers

        private sealed class JsonMember
        {
            internal string Name;
            internal int ValueStart;
            internal int ValueEnd;
            internal string ValueRaw;
            internal bool IsObject;
            internal bool IsContainer;
        }

        private sealed class TextReplacement
        {
            internal int Start;
            internal int Length;
            internal string Text;
        }

        private sealed class DefaultSection
        {
            internal string Name;
            internal string ValueRaw;
            internal List<JsonMember> Scalars;
        }

        private static HashSet<string> _knownSections;

        private static HashSet<string> KnownSections()
        {
            if (_knownSections != null) return _knownSections;
            HashSet<string> known = new HashSet<string>(StringComparer.Ordinal);
            string error;
            List<DefaultSection> defaults = ParseDefaults(out error);
            if (defaults != null)
            {
                for (int i = 0; i < defaults.Count; i++) known.Add(defaults[i].Name);
            }
            _knownSections = known;
            return known;
        }

        private static List<DefaultSection> ParseDefaults(out string error)
        {
            error = null;
            List<DefaultSection> sections = new List<DefaultSection>();
            int rootStart;
            int rootEnd;
            List<JsonMember> rootMembers;
            if (!ReadRootObject(RWConfig.DefaultJson, out rootStart, out rootEnd, out rootMembers, out error))
            {
                return null;
            }
            for (int i = 0; i < rootMembers.Count; i++)
            {
                JsonMember member = rootMembers[i];
                if (!member.IsObject) continue;
                List<JsonMember> inner;
                if (!ReadMembers(RWConfig.DefaultJson, member.ValueStart, member.ValueEnd - 1, out inner, out error))
                {
                    return null;
                }
                DefaultSection section = new DefaultSection
                {
                    Name = member.Name,
                    ValueRaw = member.ValueRaw,
                    Scalars = new List<JsonMember>()
                };
                for (int k = 0; k < inner.Count; k++)
                {
                    if (!inner[k].IsContainer) section.Scalars.Add(inner[k]);
                }
                sections.Add(section);
            }
            return sections;
        }

        private static Dictionary<string, object> ParseRootObject(string json, out string error)
        {
            error = null;
            try
            {
                Dictionary<string, object> root = global::Json.Deserialize(json) as Dictionary<string, object>;
                if (root == null)
                {
                    error = "root is not a JSON object";
                    return null;
                }
                return root;
            }
            catch (Exception ex)
            {
                error = "invalid JSON: " + ex.Message;
                return null;
            }
        }

        private static bool ReadRootObject(string json, out int start, out int end,
            out List<JsonMember> members, out string error)
        {
            start = -1;
            end = -1;
            members = new List<JsonMember>();
            error = null;
            int i = SkipWhitespace(json, 0);
            if (i < 0 || i >= json.Length || json[i] != '{')
            {
                error = "root is not a JSON object";
                return false;
            }
            int close = FindMatching(json, i);
            if (close < 0)
            {
                error = "unbalanced JSON object";
                return false;
            }
            start = i;
            end = close;
            return ReadMembers(json, start, end, out members, out error);
        }

        private static bool TryFindTopLevelObject(string json, string name, out int start, out int end,
            out List<JsonMember> members, out string error)
        {
            start = -1;
            end = -1;
            members = new List<JsonMember>();
            int rootStart;
            int rootEnd;
            List<JsonMember> rootMembers;
            if (!ReadRootObject(json, out rootStart, out rootEnd, out rootMembers, out error)) return false;
            for (int i = 0; i < rootMembers.Count; i++)
            {
                JsonMember member = rootMembers[i];
                if (!string.Equals(member.Name, name, StringComparison.Ordinal)) continue;
                if (!member.IsObject)
                {
                    error = "section " + name + " is not an object";
                    return false;
                }
                start = member.ValueStart;
                end = member.ValueEnd - 1;
                return ReadMembers(json, start, end, out members, out error);
            }
            error = "section " + name + " not found";
            return false;
        }

        private static bool ReadMembers(string json, int objectStart, int objectEnd,
            out List<JsonMember> members, out string error)
        {
            members = new List<JsonMember>();
            error = null;
            int i = SkipWhitespace(json, objectStart + 1);
            while (i < objectEnd)
            {
                i = SkipWhitespace(json, i);
                if (i >= objectEnd) break;
                if (json[i] == ',')
                {
                    i++;
                    i = SkipWhitespace(json, i);
                    if (i >= objectEnd) break;
                }
                if (json[i] != '"')
                {
                    error = "expected a member name";
                    return false;
                }
                int keyStart = i;
                int keyEnd = SkipString(json, i);
                if (keyEnd < 0)
                {
                    error = "unterminated member name";
                    return false;
                }
                string name = json.Substring(keyStart + 1, keyEnd - keyStart - 2);
                int colon = SkipWhitespace(json, keyEnd);
                if (colon >= objectEnd || json[colon] != ':')
                {
                    error = "expected ':' after " + name;
                    return false;
                }
                int valueStart = SkipWhitespace(json, colon + 1);
                int valueEnd = ScanValueEnd(json, valueStart, objectEnd);
                if (valueEnd < 0)
                {
                    error = "invalid value for " + name;
                    return false;
                }
                char first = valueStart < json.Length ? json[valueStart] : '\0';
                members.Add(new JsonMember
                {
                    Name = name,
                    ValueStart = valueStart,
                    ValueEnd = valueEnd,
                    ValueRaw = json.Substring(valueStart, valueEnd - valueStart),
                    IsObject = first == '{',
                    IsContainer = first == '{' || first == '['
                });
                i = valueEnd;
            }
            return true;
        }

        private static bool ReadArrayItems(string json, int arrayStart,
            out List<JsonMember> items, out string error)
        {
            items = new List<JsonMember>();
            error = null;
            int i = SkipWhitespace(json, arrayStart);
            if (i < 0 || i >= json.Length || json[i] != '[')
            {
                error = "expected a JSON array";
                return false;
            }
            int close = FindMatching(json, i);
            if (close < 0)
            {
                error = "unbalanced JSON array";
                return false;
            }
            int pos = SkipWhitespace(json, i + 1);
            while (pos < close)
            {
                if (json[pos] == ',')
                {
                    pos++;
                    pos = SkipWhitespace(json, pos);
                    if (pos >= close) break;
                }
                int valueStart = pos;
                int valueEnd = ScanValueEnd(json, valueStart, close);
                if (valueEnd < 0)
                {
                    error = "invalid array item";
                    return false;
                }
                char first = json[valueStart];
                items.Add(new JsonMember
                {
                    Name = "",
                    ValueStart = valueStart,
                    ValueEnd = valueEnd,
                    ValueRaw = json.Substring(valueStart, valueEnd - valueStart),
                    IsObject = first == '{',
                    IsContainer = first == '{' || first == '['
                });
                pos = SkipWhitespace(json, valueEnd);
            }
            return true;
        }

        private static string InsertMember(string json, int objectStart, int objectEnd,
            List<JsonMember> members, string key, string valueRaw)
        {
            if (json == null || objectStart < 0 || objectEnd <= objectStart || objectEnd >= json.Length) return null;
            if (members == null) return null;
            string closingIndent = LineIndent(json, objectEnd);
            string memberIndent = closingIndent + "  ";
            if (members.Count == 0)
            {
                string insert = "\n" + memberIndent + Quote(key) + ": " + valueRaw
                    + "\n" + closingIndent;
                return json.Substring(0, objectStart + 1) + insert + json.Substring(objectEnd);
            }
            int lastEnd = members[members.Count - 1].ValueEnd;
            return json.Substring(0, lastEnd) + ",\n" + memberIndent + Quote(key) + ": " + valueRaw
                + json.Substring(lastEnd);
        }

        private static int ScanValueEnd(string s, int start, int objectEnd)
        {
            int i = SkipWhitespace(s, start);
            if (i >= objectEnd) return -1;
            char c = s[i];
            if (c == '"')
            {
                int end = SkipString(s, i);
                return end < 0 || end > objectEnd ? -1 : end;
            }
            if (c == '{' || c == '[')
            {
                int end = FindMatching(s, i);
                return end < 0 || end + 1 > objectEnd ? -1 : end + 1;
            }
            int j = i;
            while (j < objectEnd && s[j] != ',' && s[j] != '}' && s[j] != ']' && !char.IsWhiteSpace(s[j]))
            {
                j++;
            }
            return j > i ? j : -1;
        }

        private static int FindMatching(string s, int openIndex)
        {
            if (openIndex < 0 || openIndex >= s.Length) return -1;
            char open = s[openIndex];
            if (open != '{' && open != '[') return -1;
            char close = open == '{' ? '}' : ']';
            int depth = 0;
            for (int i = openIndex; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"')
                {
                    int end = SkipString(s, i);
                    if (end < 0) return -1;
                    i = end - 1;
                    continue;
                }
                if (c == open) depth++;
                else if (c == close)
                {
                    depth--;
                    if (depth == 0) return i;
                }
            }
            return -1;
        }

        private static int SkipString(string s, int start)
        {
            if (start < 0 || start >= s.Length || s[start] != '"') return -1;
            int i = start + 1;
            while (i < s.Length)
            {
                char c = s[i];
                if (c == '\\')
                {
                    i += 2;
                    continue;
                }
                if (c == '"') return i + 1;
                i++;
            }
            return -1;
        }

        private static int SkipWhitespace(string s, int i)
        {
            while (i >= 0 && i < s.Length && char.IsWhiteSpace(s[i])) i++;
            return i;
        }

        private static string LineIndent(string s, int index)
        {
            int lineStart = index;
            while (lineStart > 0 && s[lineStart - 1] != '\n') lineStart--;
            int i = lineStart;
            while (i < index && (s[i] == ' ' || s[i] == '\t')) i++;
            return s.Substring(lineStart, i - lineStart);
        }

        private static string Quote(string key)
        {
            return "\"" + key.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }
    }
}
