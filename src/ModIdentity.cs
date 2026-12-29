using System;

namespace AIGame2.RWProto
{
    internal static class ModIdentity
    {
        internal const string ModId = "wasteland_firearms";
        internal const string PluginGuid = "com.wasteland.firearms";
        internal const string PeerPluginGuid = "aigame2.rwproto";
        internal const string PluginName = "Wasteland Firearms";
        internal const string PluginVersion = "1.0.2";
        internal const string BackupFolderName = "WastelandFirearms";
        internal const string AssemblyName = "WastelandFirearms";
        internal const string Track = "public";
    }

    /// <summary>
    /// Pure conflict policy. The public and test builds must never initialise
    /// at the same time. Layer 1 is an AppDomain-wide owner lock; layer 2
    /// checks BepInEx's loaded-plugin table for older peers.
    /// </summary>
    internal static class ModConflictGuard
    {
        internal const string ActiveTrackOwnerKey = "WastelandFirearms.ActiveTrackOwner";

        internal static bool TryAcquire(
            string pluginGuid,
            string peerPluginGuid,
            Func<string, object> getData,
            Action<string, object> setData,
            Func<string, bool> isPeerLoaded,
            out string conflictingOwner)
        {
            conflictingOwner = null;
            if (string.IsNullOrEmpty(pluginGuid) || getData == null || setData == null)
            {
                return false;
            }

            string owner = getData(ActiveTrackOwnerKey) as string;
            if (!string.IsNullOrEmpty(owner) && owner != pluginGuid)
            {
                conflictingOwner = owner;
                return false;
            }

            bool alreadyOwnsLock = owner == pluginGuid;
            if (!alreadyOwnsLock && isPeerLoaded != null
                && !string.IsNullOrEmpty(peerPluginGuid) && isPeerLoaded(peerPluginGuid))
            {
                conflictingOwner = peerPluginGuid;
                return false;
            }

            if (!alreadyOwnsLock)
            {
                setData(ActiveTrackOwnerKey, pluginGuid);
            }
            return true;
        }
    }
}
