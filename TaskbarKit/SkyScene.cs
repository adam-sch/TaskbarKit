using System.Drawing.Drawing2D;

namespace TaskbarKit;

/// <summary>
/// The small landscape along the top of the weather card: the sky as it is
/// now. The sun crosses it between its rising and its setting, and the moon
/// the night, in its real phase. The light follows the hour, cloud greys it,
/// and what is falling falls. It is one still picture, drawn when the card is.
/// </summary>
internal static class SkyScene
{
    /// <param name="Cover">How much of the sky is cloud, 0 to 1.</param>
    /// <param name="Rise">
    /// Today's sunrise; a plain guess when the reading has none. Near the poles
    /// Open-Meteo gives midnight for both when the sun stays down, and midnight
    /// to midnight when it stays up.
    /// </param>
    internal readonly record struct Sky(WeatherKind Kind, double Cover, DateTime Now, DateTime Rise, DateTime Set)
    {
        public static Sky Of(WeatherSnapshot weather, DateTime now)
        {
            var rise = weather.Sunrise ?? now.Date.AddHours(6.5);
            var set = weather.Sunset ?? now.Date.AddHours(18.5);
            double cover = weather.Code switch
            {
                0 => 0,
                1 => 0.18,
                2 => 0.5,
                _ => 1,
            };
            return new Sky(weather.Kind, cover, now, rise, set);
        }

        /// <summary>The sun doesn't set today.</summary>
        public bool AlwaysUp => Set - Rise >= TimeSpan.FromHours(24);

        /// <summary>The sun doesn't rise today.</summary>
        public bool NeverUp => Set <= Rise;

        public bool IsDay => AlwaysUp || (Now >= Rise && Now < Set);

        /// <summary>How far the sun, or at night the moon, is on its way across, 0 to 1.</summary>
        public double Along
        {
            get
            {
                if (AlwaysUp || NeverUp)
                    return Now.TimeOfDay / TimeSpan.FromDays(1);

                if (IsDay)
                    return (Now - Rise) / (Set - Rise);

                var night = TimeSpan.FromDays(1) - (Set - Rise);
                var since = Now >= Set ? Now - Set : Now - Set.AddDays(-1);
                return night > TimeSpan.Zero ? Math.Clamp(since / night, 0, 1) : 0.5;
            }
        }

        /// <summary>1 at the moment the sun is on the horizon, 0 from about an hour and a quarter either side.</summary>
        public double Dusk
        {
            get
            {
                if (AlwaysUp || NeverUp)
                    return 0;

                double minutes = Math.Min(Math.Abs((Now - Rise).TotalMinutes), Math.Abs((Now - Set).TotalMinutes));
                return Math.Clamp(1 - minutes / 75, 0, 1);
            }
        }
    }

    private static readonly Color[] Day = [Color.FromArgb(0x35, 0x43, 0x4f), Color.FromArgb(0x54, 0x65, 0x70), Color.FromArgb(0x93, 0x97, 0x8e)];
    private static readonly Color[] Night = [Color.FromArgb(0x11, 0x11, 0x17), Color.FromArgb(0x1d, 0x1d, 0x27), Color.FromArgb(0x35, 0x32, 0x3f)];
    private static readonly Color[] Low = [Color.FromArgb(0x2b, 0x29, 0x37), Color.FromArgb(0x6a, 0x48, 0x4d), Color.FromArgb(0xdb, 0x8d, 0x56)];
    private static readonly Color[] GreyDay = [Color.FromArgb(0x35, 0x38, 0x3a), Color.FromArgb(0x4b, 0x4e, 0x50), Color.FromArgb(0x6a, 0x6c, 0x6c)];
    private static readonly Color[] GreyNight = [Color.FromArgb(0x15, 0x15, 0x18), Color.FromArgb(0x1f, 0x1f, 0x23), Color.FromArgb(0x30, 0x30, 0x34)];

    /// <summary>Paints the scene over a box whose bottom runs into <paramref name="ground"/>.</summary>
    /// <param name="unit">Pixels per DIP.</param>
    public static void Paint(Graphics g, RectangleF box, Sky sky, float unit, Color ground)
    {
        var state = g.Save();
        g.SetClip(box);
        try
        {
            // The same picture every time: only the weather and the hour change it.
            var chance = new Random(7);
            float w = box.Width, h = box.Height;
            float horizon = box.Y + h - 34 * unit;
            bool day = sky.IsDay;
            double grey = sky.Cover * sky.Cover * 0.92;

            var light = Mix(day ? Day : Night, Low, sky.Dusk);
            light = Mix(light, day ? GreyDay : GreyNight, grey);
            using (var air = new LinearGradientBrush(new RectangleF(box.X, box.Y - 1, w, horizon - box.Y + 14 * unit), light[0], light[2], LinearGradientMode.Vertical))
            {
                air.InterpolationColors = new ColorBlend { Colors = light, Positions = [0f, 0.55f, 1f] };
                g.FillRectangle(air, box);
            }

            if (!day)
                Stars(g, box, horizon, unit, chance, (1 - sky.Dusk) * (1 - sky.Cover));

            // The sun and the moon keep to the right of the words, and go from
            // the horizon at one side to the horizon at the other.
            float along = (float)sky.Along;
            float x = box.X + w * (0.46f + 0.47f * along);
            float y = horizon - MathF.Sin(MathF.PI * along) * (horizon - box.Y - 38 * unit) + 2 * unit;
            if (day)
                Sun(g, x, y, unit, sky);
            else
                Moon(g, x, y, unit, sky);

            Clouds(g, box, unit, sky, light, x, y);
            if (sky.Kind == WeatherKind.Thunder)
                Lightning(g, box.X + w * 0.71f, box.Y + 52 * unit, unit);

            Hills(g, box, horizon, unit, light, ground, chance);
            Falling(g, box, unit, sky.Kind, chance);
            if (sky.Kind == WeatherKind.Fog)
                Fog(g, box, horizon, unit, light[2]);

            // A little shade on the left, so the words read against any sky.
            using var shade = new LinearGradientBrush(new RectangleF(box.X - 1, box.Y, w * 0.6f + 2, h), Color.FromArgb(day ? 110 : 70, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), LinearGradientMode.Horizontal);
            g.FillRectangle(shade, box.X, box.Y, w * 0.6f, h);
        }
        finally
        {
            g.Restore(state);
        }
    }

    private static Color[] Mix(Color[] from, Color[] to, double amount) =>
        [Theme.Blend(from[0], to[0], amount), Theme.Blend(from[1], to[1], amount), Theme.Blend(from[2], to[2], amount)];

    private static void Stars(Graphics g, RectangleF box, float horizon, float unit, Random chance, double shown)
    {
        for (int i = 0; i < 90; i++)
        {
            float x = box.X + chance.NextSingle() * box.Width;
            float y = box.Y + MathF.Pow(chance.NextSingle(), 1.4f) * (horizon - box.Y);
            float size = (0.9f + chance.NextSingle() * chance.NextSingle() * 1.9f) * unit;
            int alpha = (int)((90 + chance.Next(165)) * shown);
            if (alpha < 8)
                continue;

            using var brush = new SolidBrush(Color.FromArgb(alpha, 0xf2, 0xf0, 0xff));
            g.FillEllipse(brush, x, y, size, size);
        }
    }

    private static void Sun(Graphics g, float x, float y, float unit, Sky sky)
    {
        double through = 1 - sky.Cover * 0.75;
        Color colour = Theme.Blend(Color.FromArgb(0xff, 0xe9, 0xb8), Color.FromArgb(0xff, 0xb0, 0x66), sky.Dusk);
        Theme.Glow(g, new PointF(x, y), 120 * unit, Color.FromArgb((int)(105 * through), colour));
        Theme.Glow(g, new PointF(x, y), 46 * unit, Color.FromArgb((int)(150 * through), colour));
        if (sky.Cover > 0.8)
            return;

        float r = 17 * unit;
        using var disc = new SolidBrush(colour);
        g.FillEllipse(disc, x - r, y - r, r * 2, r * 2);
    }

    // The moon in its phase, lit from the right while it grows, as it is seen
    // from the northern half of the world.
    private static void Moon(Graphics g, float x, float y, float unit, Sky sky)
    {
        double through = 1 - sky.Cover * 0.8;
        double phase = Phase(sky.Now.ToUniversalTime());
        double lit = (1 - Math.Cos(2 * Math.PI * phase)) / 2;
        Color colour = Color.FromArgb(0xe4, 0xe3, 0xf4);
        Theme.Glow(g, new PointF(x, y), 80 * unit, Color.FromArgb((int)((30 + 60 * lit) * through), colour));
        if (sky.Cover > 0.8)
            return;

        float r = 16 * unit;
        using (var dark = new SolidBrush(Color.FromArgb(70, 0x8a, 0x8a, 0xa0)))
            g.FillEllipse(dark, x - r, y - r, r * 2, r * 2);

        using var shape = LitPart(phase, x, y, r);
        using var brush = new SolidBrush(colour);
        g.FillPath(brush, shape);
    }

    /// <summary>How far the moon is through its month: 0 new, a half full.</summary>
    internal static double Phase(DateTime utc)
    {
        const double Month = 29.530588853;
        double days = (utc - new DateTime(2000, 1, 6, 18, 14, 0, DateTimeKind.Utc)).TotalDays;
        return (days % Month + Month) % Month / Month;
    }

    // Half the rim, closed by the line between light and dark, which is half
    // of an ellipse as wide as the phase makes it.
    private static GraphicsPath LitPart(double phase, float x, float y, float r)
    {
        bool growing = phase < 0.5;
        float bulge = (float)Math.Cos(2 * Math.PI * phase) * r;
        float across = Math.Max(0.5f, Math.Abs(bulge));
        var path = new GraphicsPath();
        path.AddArc(x - r, y - r, r * 2, r * 2, -90, growing ? 180 : -180);
        bool right = bulge > 0 == growing;
        path.AddArc(x - across, y - r, across * 2, r * 2, 90, right ? -180 : 180);
        path.CloseFigure();
        return path;
    }

    private static void Clouds(Graphics g, RectangleF box, float unit, Sky sky, Color[] light, float sunX, float sunY)
    {
        if (sky.Cover <= 0)
            return;

        // Lit by the sky they are in: paler than it by day, only just by night.
        Color top = Theme.Blend(light[2], Color.White, sky.IsDay ? 0.42 : 0.16);
        Color under = Theme.Blend(light[1], Color.Black, 0.12);
        float w = box.Width;
        if (sky.Cover < 0.3)
        {
            Cloud(g, box.X + w * 0.80f, box.Y + 74 * unit, 84 * unit, top, under, 120);
            return;
        }

        if (sky.Cover < 0.8)
        {
            // One of them always crosses the sun or the moon, as in the icon.
            Cloud(g, box.X + w * 0.50f, box.Y + 66 * unit, 78 * unit, top, under, 120);
            Cloud(g, box.X + w * 0.84f, box.Y + 40 * unit, 92 * unit, top, under, 130);
            Cloud(g, sunX - 16 * unit, sunY + 2 * unit, 104 * unit, top, under, 215);
            return;
        }

        Cloud(g, box.X + w * 0.28f, box.Y + 6 * unit, 170 * unit, top, under, 70);
        Cloud(g, box.X + w * 0.70f, box.Y + 0 * unit, 210 * unit, top, under, 95);
        Cloud(g, box.X + w * 0.42f, box.Y + 22 * unit, 170 * unit, top, under, 150);
        Cloud(g, box.X + w * 0.78f, box.Y + 40 * unit, 150 * unit, top, under, 170);
        Cloud(g, box.X + w * 0.57f, box.Y + 34 * unit, 190 * unit, top, under, 225);
    }

    /// <summary>A cloud whose box starts at (x, y): pale at its top, fading into the sky underneath.</summary>
    private static void Cloud(Graphics g, float x, float y, float width, Color top, Color under, int alpha)
    {
        using var shape = new GraphicsPath(FillMode.Winding);
        void Puff(float cx, float cy, float r) => shape.AddEllipse(x + (cx - r) * width, y + (cy - r) * width, r * 2 * width, r * 2 * width);
        Puff(0.15f, 0.31f, 0.10f);
        Puff(0.32f, 0.22f, 0.16f);
        Puff(0.54f, 0.17f, 0.17f);
        Puff(0.74f, 0.25f, 0.14f);
        Puff(0.88f, 0.32f, 0.09f);
        using (var body = CardCanvas.Rounded(new RectangleF(x + 0.05f * width, y + 0.24f * width, 0.92f * width, 0.17f * width), 0.085f * width))
            shape.AddPath(body, false);

        using var brush = new LinearGradientBrush(new RectangleF(x, y - 1, width, 0.42f * width + 2), Color.FromArgb(alpha, top), Color.FromArgb(alpha * 7 / 10, under), LinearGradientMode.Vertical);
        g.FillPath(brush, shape);
    }

    private static void Lightning(Graphics g, float x, float y, float unit)
    {
        Color colour = Color.FromArgb(0xf4, 0xd9, 0x8c);
        Theme.Glow(g, new PointF(x, y + 34 * unit), 74 * unit, Color.FromArgb(96, 0xc9, 0xb2, 0xf0));
        PointF[] bolt = [new(6, 0), new(-9, 32), new(1, 32), new(-7, 66), new(16, 24), new(5, 24), new(14, 0)];
        for (int i = 0; i < bolt.Length; i++)
            bolt[i] = new PointF(x + bolt[i].X * unit, y + bolt[i].Y * unit);
        using var brush = new SolidBrush(colour);
        g.FillPolygon(brush, bolt);
    }

    private static void Hills(Graphics g, RectangleF box, float horizon, float unit, Color[] light, Color ground, Random chance)
    {
        // The further the hill, the more of the sky's light is on it.
        float w = box.Width, bottom = box.Bottom + 1;
        Color far = Theme.Blend(light[2], ground, 0.62);
        Color near = Theme.Blend(light[2], ground, 0.84);

        using (var brush = new SolidBrush(far))
        using (var hill = Hill([(0f, 6), (0.16f, -9), (0.34f, 5), (0.55f, -4), (0.74f, 7), (0.9f, -6), (1f, 0)]))
            g.FillPath(brush, hill);

        // A few firs along the nearer slope.
        using (var brush = new SolidBrush(near))
        {
            using (var hill = Hill([(0f, 14), (0.2f, 18), (0.42f, 8), (0.66f, 17), (0.86f, 7), (1f, 14)]))
                g.FillPath(brush, hill);
            foreach (float at in (float[])[0.39f, 0.41f, 0.424f, 0.45f, 0.795f, 0.82f, 0.838f, 0.86f, 0.884f])
            {
                float tall = (13 + chance.Next(11)) * unit, half = tall * 0.25f;
                float x = box.X + at * w, foot = horizon + 13 * unit;
                g.FillPolygon(brush, (PointF[])[new(x - half, foot), new(x, foot - tall), new(x + half, foot)]);
            }
        }

        using (var brush = new SolidBrush(ground))
        using (var hill = Hill([(0f, 27), (0.3f, 22), (0.62f, 29), (1f, 20)]))
            g.FillPath(brush, hill);

        GraphicsPath Hill((float At, float Down)[] ridge)
        {
            var points = ridge.Select(p => new PointF(box.X + p.At * w, horizon + p.Down * unit)).ToArray();
            var path = new GraphicsPath();
            path.AddCurve(points, 0.5f);
            path.AddLine(box.Right, bottom, box.X, bottom);
            path.CloseFigure();
            return path;
        }
    }

    private static void Falling(Graphics g, RectangleF box, float unit, WeatherKind kind, Random chance)
    {
        if (kind == WeatherKind.Snow)
        {
            for (int i = 0; i < 110; i++)
            {
                float size = (1.2f + chance.NextSingle() * 2.2f) * unit;
                using var flake = new SolidBrush(Color.FromArgb(90 + chance.Next(130), 0xf4, 0xf6, 0xfa));
                g.FillEllipse(flake, box.X + chance.NextSingle() * box.Width, box.Y + chance.NextSingle() * (box.Height - 10 * unit), size, size);
            }

            return;
        }

        int drops = kind switch { WeatherKind.Rain => 120, WeatherKind.Thunder => 100, WeatherKind.Drizzle => 60, _ => 0 };
        float length = kind == WeatherKind.Drizzle ? 6 : 12;
        for (int i = 0; i < drops; i++)
        {
            float x = box.X + chance.NextSingle() * (box.Width + 10 * unit), y = box.Y + chance.NextSingle() * (box.Height - 22 * unit);
            float tall = length * (0.6f + chance.NextSingle() * 0.7f) * unit;
            using var pen = new Pen(Color.FromArgb(50 + chance.Next(90), 0xa9, 0xcb, 0xe6), 1.1f * unit) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(pen, x, y, x - tall * 0.28f, y + tall);
        }
    }

    private static void Fog(Graphics g, RectangleF box, float horizon, float unit, Color light)
    {
        foreach (var (at, down, wide, alpha) in ((float, float, float, int)[])[(-0.1f, -30, 0.8f, 46), (0.35f, -16, 0.8f, 60), (-0.05f, 0, 0.7f, 66), (0.42f, 12, 0.7f, 56)])
        {
            var band = new RectangleF(box.X + at * box.Width, horizon + down * unit, wide * box.Width, 13 * unit);
            using var shape = CardCanvas.Rounded(band, band.Height / 2);
            using var brush = new SolidBrush(Color.FromArgb(alpha, Theme.Blend(light, Color.White, 0.35)));
            g.FillPath(brush, shape);
        }
    }
}
