using System.Globalization;
using System.Text;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release kill-ammo selection snapshot. FillRatios / Shortages / Weights are indexed in the
    /// same order as WeaponsConfig.Entries so the [loot] log can print all three weapons.
    /// </summary>
    internal sealed class AmmoScarcityPick
    {
        internal int Index = -1;
        internal int HeldIndex = -1;
        internal float[] FillRatios = new float[0];
        internal float[] Shortages = new float[0];
        internal float[] Weights = new float[0];
        internal float TotalWeight;
        internal float Roll;
        internal bool HeldBiasApplied;
        internal bool AllAtReserveCap;
    }

    /// <summary>
    /// release scarcity-weighted kill ammo choice. For every configured weapon:
    ///   fillRatio = (mag + reserve) / (magazineSize + reserveCap)
    ///   reserveCap = ceil(reserveAmmo * weapons.reserveCapMultiplier)
    /// A weapon already at its reserve cap has weight 0 (a drop could only overflow and be
    /// wasted); every other weapon is weighted by shortage^exponent, where shortage = 1 - fill.
    /// When all fill ratios are within ammoHeldBiasMaxSpread and the emptiest weapon is still at
    /// least ammoHeldBiasMinFill, the currently held weapon receives a small additive bias.
    /// Selection is deterministic for a supplied roll in [0, 1), which keeps the config self-test
    /// free of UnityEngine.Random. Runtime passes UnityEngine.Random.value.
    /// </summary>
    internal static class AmmoSelection
    {
        internal const float Epsilon = 0.000001f;

        internal static AmmoScarcityPick Pick(WeaponsConfig cfg, LootConfig loot, int[] mags, int[] reserves,
            int heldIndex, float roll01)
        {
            AmmoScarcityPick pick = new AmmoScarcityPick();
            int count = cfg != null && cfg.Entries != null ? cfg.Entries.Count : 0;
            pick.FillRatios = new float[count];
            pick.Shortages = new float[count];
            pick.Weights = new float[count];
            pick.HeldIndex = heldIndex >= 0 && heldIndex < count ? heldIndex : -1;
            pick.Roll = Mathf.Clamp01(roll01);
            if (count == 0)
            {
                pick.AllAtReserveCap = true;
                return pick;
            }

            float exponent = loot != null ? loot.AmmoShortageExponent : 2f;
            float maxFill = float.NegativeInfinity;
            float minFill = float.PositiveInfinity;
            bool allAtCap = true;
            for (int i = 0; i < count; i++)
            {
                WeaponDef def = cfg.Entries[i];
                int magCap = def != null ? Mathf.Max(1, def.MagazineSize) : 1;
                float multiplier = cfg != null ? cfg.ReserveCapMultiplier : 2f;
                int reserveCap = def != null
                    ? Mathf.Max(0, Mathf.CeilToInt(def.ReserveAmmo * multiplier))
                    : 0;
                int mag = mags != null && i < mags.Length ? Mathf.Max(0, mags[i]) : 0;
                int reserve = reserves != null && i < reserves.Length ? Mathf.Max(0, reserves[i]) : 0;
                int denominator = magCap + reserveCap;
                float fill = denominator > 0
                    ? Mathf.Clamp01((mag + reserve) / (float)denominator)
                    : 0f;
                float shortage = 1f - fill;
                bool atCap = reserve >= reserveCap;
                float weight = atCap ? 0f : Mathf.Pow(Mathf.Max(0f, shortage), exponent);
                if (!atCap) allAtCap = false;
                pick.FillRatios[i] = fill;
                pick.Shortages[i] = shortage;
                pick.Weights[i] = weight;
                if (fill > maxFill) maxFill = fill;
                if (fill < minFill) minFill = fill;
            }

            // Held-weapon bias only when the three weapons are close to each other and all are
            // still comfortably supplied; an empty weapon never gets the comfort bias.
            if (pick.HeldIndex >= 0 && pick.Weights[pick.HeldIndex] > 0f
                && loot != null
                && maxFill - minFill <= loot.AmmoHeldBiasMaxSpread
                && minFill >= loot.AmmoHeldBiasMinFill
                && loot.AmmoHeldBias > 0f)
            {
                pick.Weights[pick.HeldIndex] += loot.AmmoHeldBias;
                pick.HeldBiasApplied = true;
            }

            float total = 0f;
            for (int i = 0; i < count; i++) total += pick.Weights[i];
            pick.TotalWeight = total;
            pick.AllAtReserveCap = allAtCap;
            if (allAtCap || total <= Epsilon) return pick;

            float target = pick.Roll * total;
            float cumulative = 0f;
            for (int i = 0; i < count; i++)
            {
                float weight = pick.Weights[i];
                if (weight <= 0f) continue;
                cumulative += weight;
                if (target < cumulative)
                {
                    pick.Index = i;
                    return pick;
                }
            }
            // Floating-point rounding at roll == 1: fall back to the last eligible weapon.
            for (int i = count - 1; i >= 0; i--)
            {
                if (pick.Weights[i] > 0f)
                {
                    pick.Index = i;
                    break;
                }
            }
            return pick;
        }

        internal static string Describe(AmmoScarcityPick pick, WeaponsConfig cfg, int heldIndex)
        {
            StringBuilder text = new StringBuilder();
            int count = cfg != null && cfg.Entries != null ? cfg.Entries.Count : 0;
            string selected = "none";
            if (pick != null && pick.Index >= 0 && pick.Index < count)
            {
                selected = cfg.Entries[pick.Index].Id;
            }
            string held = "none";
            if (heldIndex >= 0 && heldIndex < count) held = cfg.Entries[heldIndex].Id;
            text.Append("selected=").Append(selected);
            text.Append(" held=").Append(held);
            text.Append(" bias=").Append(pick != null && pick.HeldBiasApplied ? "on" : "off");
            text.Append(" roll=").Append((pick != null ? pick.Roll : 0f).ToString("0.000", CultureInfo.InvariantCulture));
            text.Append(" fills=");
            for (int i = 0; i < count; i++)
            {
                if (i > 0) text.Append(",");
                text.Append(cfg.Entries[i].Id).Append(":")
                    .Append((pick != null && i < pick.FillRatios.Length ? pick.FillRatios[i] : 0f)
                        .ToString("0.00", CultureInfo.InvariantCulture));
            }
            text.Append(" weights=");
            for (int i = 0; i < count; i++)
            {
                if (i > 0) text.Append(",");
                text.Append(cfg.Entries[i].Id).Append(":")
                    .Append((pick != null && i < pick.Weights.Length ? pick.Weights[i] : 0f)
                        .ToString("0.00", CultureInfo.InvariantCulture));
            }
            text.Append(" total=").Append((pick != null ? pick.TotalWeight : 0f)
                .ToString("0.00", CultureInfo.InvariantCulture));
            if (pick != null && pick.AllAtReserveCap) text.Append(" reason=all_full");
            return text.ToString();
        }
    }
}
