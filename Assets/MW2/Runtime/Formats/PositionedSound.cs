namespace MW2.Formats
{
    /// <summary>Volume, pan and arrival of positioned sounds: Sound_PlayPositioned 0x10007081.</summary>
    public static class PositionedSound
    {
        /// <summary>
        /// Sound_DistanceVolume 0x10007648: 100 - ((d / 100)^2 * 100) / 250000 in whole numbers, 0 beyond 50000. The unit of d
        /// is the caller's: metres for a positioned sound (0x10007081 divides by 100 first), model units for the loops of the
        /// scene (0x100072d8). So a shot 1 km away is as loud as one at hand, while a windmill falls silent at 500 m.
        /// </summary>
        public static int DistanceVolume(float d)
        {
            if (d > 50000f) return 0;
            d /= 100f;
            return 100 - (int)(d * d) * 100 / 250000;
        }

        /// <summary>FUN_100071e9 0x100071e9: Miles pan (64 = middle, 127 = right) from the sine of the bearing to the right
        /// of the view. The factor 10000 puts nearly every sound off the view axis on one side.</summary>
        public static int Pan(float right)
        {
            int pan = (int)(right * 10000f) + 0x40;
            return pan < 0xf ? 0xf : pan > 0x6f ? 0x6f : pan;
        }

        /// <summary>_DAT_10090144: ticks of 1/181 s per model unit, so the sound travels at about 330 m/s.</summary>
        public const float TicksPerUnit = 0.00549f;
        public const float SecondsPerMetre = TicksPerUnit * 100f / 181f;
    }
}
