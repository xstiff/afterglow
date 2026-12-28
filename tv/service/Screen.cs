using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Afterglow
{
    /// <summary>
    /// Reads colours through the TV's own picture library. This is not a public Samsung API: the
    /// functions have a different prefix on different TVs, and a TV update can take them away.
    /// </summary>
    public sealed class Screen : IScreen
    {
        const string Library = "/usr/lib/libvideoenhance.so";
        const int Tries = 20;

        [StructLayout(LayoutKind.Sequential)]
        struct Limits { public int Slots, SpotWidth, SpotHeight, SettleMs, Width, Height; }

        [StructLayout(LayoutKind.Sequential)]
        struct Pixel { public int R, G, B; }  // 0 to 1023

        delegate int GetLimits(out Limits limits);
        delegate int SetPosition(int slot, int x, int y);
        delegate int GetPixel(int slot, out Pixel pixel);

        [DllImport(Library, EntryPoint = "ppi_ve_get_rgb_measure_condition")] static extern int PpiLimits(out Limits l);
        [DllImport(Library, EntryPoint = "ppi_ve_set_rgb_measure_position")] static extern int PpiPosition(int slot, int x, int y);
        [DllImport(Library, EntryPoint = "ppi_ve_get_rgb_measure_pixel")] static extern int PpiPixel(int slot, out Pixel p);
        [DllImport(Library, EntryPoint = "ve_get_rgb_measure_condition")] static extern int VeLimits(out Limits l);
        [DllImport(Library, EntryPoint = "ve_set_rgb_measure_position")] static extern int VePosition(int slot, int x, int y);
        [DllImport(Library, EntryPoint = "ve_get_rgb_measure_pixel")] static extern int VePixel(int slot, out Pixel p);
        [DllImport(Library, EntryPoint = "cs_ve_get_rgb_measure_condition")] static extern int CsLimits(out Limits l);
        [DllImport(Library, EntryPoint = "cs_ve_set_rgb_measure_position")] static extern int CsPosition(int slot, int x, int y);
        [DllImport(Library, EntryPoint = "cs_ve_get_rgb_measure_pixel")] static extern int CsPixel(int slot, out Pixel p);

        Limits limits;
        readonly SetPosition setPosition;
        readonly GetPixel getPixel;
        byte[][] before;  // what the last read found
        readonly Dictionary<(double, double), byte[][]> known = new Dictionary<(double, double), byte[][]>();  // the last colours by first point

        Screen(Limits limits, SetPosition setPosition, GetPixel getPixel)
        {
            this.limits = limits;
            this.setPosition = setPosition;
            this.getPixel = getPixel;
        }

        public int Slots => limits.Slots;

        /// <summary>Null when the picture cannot be read, now or on this TV at all.</summary>
        public static Screen Find() =>
            Try(PpiLimits, PpiPosition, PpiPixel) ?? Try(VeLimits, VePosition, VePixel) ?? Try(CsLimits, CsPosition, CsPixel);

        static Screen Try(GetLimits getLimits, SetPosition setPosition, GetPixel getPixel)
        {
            try
            {
                bool ok = getLimits(out Limits l) >= 0 && l.Slots > 0 && l.Width > 0 && l.Height > 0;
                return ok ? new Screen(l, setPosition, getPixel) : null;
            }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { return null; }
        }

        public async Task<byte[][]> Read((double X, double Y)[] points)
        {
            var placed = new bool[points.Length];
            for (int i = 0; i < points.Length; i++)
            {
                placed[i] = setPosition(i, Corner(points[i].X, limits.Width, limits.SpotWidth), Corner(points[i].Y, limits.Height, limits.SpotHeight)) >= 0;
            }
            // The colours of the new places come with the next picture. On an S85F that was always within 13 of the
            // 20 ms it asks for. A read that is too early gives the previous places. When it looks like that,
            // and not like what was here before, wait the rest and read again.
            int early = limits.SettleMs * 7 / 10;
            if (early > 0) await Task.Delay(early).ConfigureAwait(false);
            byte[][] found = await Get(placed).ConfigureAwait(false);
            known.TryGetValue(points[0], out byte[][] here);
            if (early > 0 && Alike(found, before) && !(here != null && Alike(found, here)))
            {
                await Task.Delay(limits.SettleMs - early).ConfigureAwait(false);
                found = await Get(placed).ConfigureAwait(false);
            }
            before = known[points[0]] = found;
            return found;
        }

        async Task<byte[][]> Get(bool[] placed)
        {
            var found = new byte[placed.Length][];
            for (int i = 0; i < placed.Length; i++)
            {
                for (int attempt = 0; placed[i] && found[i] == null && attempt < Tries; attempt++)
                {
                    if (getPixel(i, out Pixel p) >= 0 && Valid(p.R) && Valid(p.G) && Valid(p.B))
                    {
                        found[i] = new[] { (byte)(p.R >> 2), (byte)(p.G >> 2), (byte)(p.B >> 2) };
                    }
                    else await Task.Yield();
                }
            }
            return found;
        }

        // Nearly the same colours at every spot. The picture may have moved on a little since.
        static bool Alike(byte[][] a, byte[][] b)
        {
            if (b == null) return false;
            for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
            {
                if (a[i] == null || b[i] == null) continue;
                if (Math.Abs(a[i][0] - b[i][0]) + Math.Abs(a[i][1] - b[i][1]) + Math.Abs(a[i][2] - b[i][2]) > 12) return false;
            }
            return true;
        }

        static bool Valid(int v) => v >= 0 && v <= 1023;

        // The top or left of a spot centred there, kept inside the picture
        static int Corner(double at, int size, int spot) => Math.Max(0, Math.Min((int)(at * size) - spot / 2, size - spot - 1));
    }
}
