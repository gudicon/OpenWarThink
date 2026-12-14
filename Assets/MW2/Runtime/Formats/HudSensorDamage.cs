using System;

namespace MW2.Formats
{
    /// <summary>Mech_CriticalHit 0x100377ea / Hud_DamageGauges 0x10017bd1: damage each of the 34 player gauges independently.</summary>
    public static class HudSensorDamage
    {
        public const int GaugeCount = 0x22;

        /// <summary>0x10017bd1: ordinary damage uses RandomInt(10) &lt; 2; sensor damage uses &lt; 5.</summary>
        public static void Apply(int[] levels, bool sensors, Func<int, int> randomInt)
        {
            if (levels == null || levels.Length < GaugeCount) throw new ArgumentException("34 gauge levels required", nameof(levels));
            int threshold = sensors ? 5 : 2;
            for (int i = 0; i < GaugeCount; i++)
                if (randomInt(10) < threshold) levels[i]++;
        }

        /// <summary>Hud_DrawWindow 0x1003e925: only modes 3..8 flicker; damage 1 toggles the shared blank state, damage &gt;2 is dark.</summary>
        public static bool HideWindow(int level, int mode, ref bool blank, Func<int, int> randomInt)
        {
            if (mode < 3 || mode > 8) return false;
            if (level > 2) return true;
            if (level != 1) return false;
            if (blank)
            {
                if (randomInt(10) < 7) blank = false;
                return true;
            }
            if (randomInt(10) < 3) blank = true;
            return false;
        }

        /// <summary>
        /// ANM2 chunk of a world BWD (World_LoadChunks 0x100736c4 -> FUN_10025812 0x10025812): i16 flags (bit 0 play once,
        /// bit 1 hold the last frame), i16 ticks per frame, i16 1, i16 SHP id (resolution variant added at draw time). The
        /// first one loaded is animation 0, the static of a damaged HUD window; the shipped data has one, in MW2PIT
        /// (flags 0, 18 ticks, SHP 148 SNOWCLR).
        /// </summary>
        public static bool TryReadAnimation(byte[] body, int offset, int length, out int flags, out int period, out int shapeId)
        {
            flags = period = shapeId = 0;
            if (length < 8 || BitConverter.ToInt16(body, offset + 4) != 1) return false;
            flags = BitConverter.ToInt16(body, offset);
            period = BitConverter.ToInt16(body, offset + 2);
            shapeId = BitConverter.ToInt16(body, offset + 6);
            return shapeId > 0 && period != 0;
        }

        /// <summary>
        /// FUN_10025987 0x10025987: the frame of an animation at tick <paramref name="now"/> (DAT_100a663c). The first draw
        /// stores the start tick (+0xc, 0 = not started) and shows frame 0; later (now - start) / period, not below 0, looped
        /// unless flag bit 0; past the end, bit 1 holds the last frame, else the animation stops (state 1, -1 = nothing drawn).
        /// </summary>
        public static int AnimationFrame(int now, ref int start, ref bool stopped, int flags, int period, int frames)
        {
            if (stopped || frames <= 0 || period == 0) return -1;
            int frame;
            if (start == 0) { frame = 0; start = now; }
            else frame = Math.Max(0, (now - start) / period);
            if ((flags & 1) == 0) return frame % frames;
            if (frame < frames) return frame;
            if ((flags & 2) != 0) return frames - 1;
            stopped = true;
            return -1;
        }
    }
}
