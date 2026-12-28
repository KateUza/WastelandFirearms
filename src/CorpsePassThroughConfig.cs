using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release corpse pass-through tuning. Open-area bodies keep their object collision for
    /// openAreaDelaySeconds; bodies already inside a pipe / one-tile-high passage use the shorter
    /// tunnelDelaySeconds so a tunnel mouth unplugs quickly. Terrain collision is never disabled.
    /// </summary>
    internal sealed class CorpsePassThroughConfig
    {
        internal bool Enabled = true;
        internal float OpenAreaDelaySeconds = 2.0f;
        internal float TunnelDelaySeconds = 0.5f;

        internal void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            Enabled = JsonRead.Bool(s, "enabled", Enabled);
            OpenAreaDelaySeconds = JsonRead.Float(s, "openAreaDelaySeconds", OpenAreaDelaySeconds);
            TunnelDelaySeconds = JsonRead.Float(s, "tunnelDelaySeconds", TunnelDelaySeconds);
        }

        internal void Validate()
        {
            OpenAreaDelaySeconds = Mathf.Clamp(OpenAreaDelaySeconds, 0f, 10f);
            TunnelDelaySeconds = Mathf.Clamp(TunnelDelaySeconds, 0f, 10f);
        }

        internal string Describe()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "corpsePassThrough[on={0} openDelay={1:0.00}s tunnelDelay={2:0.00}s]",
                Enabled ? "on" : "off", OpenAreaDelaySeconds, TunnelDelaySeconds);
        }
    }
}
