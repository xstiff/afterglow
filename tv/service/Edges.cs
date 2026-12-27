using System;
using System.Threading.Tasks;

namespace Afterglow
{
    /// <summary>The TV's picture, readable at a few points at a time.</summary>
    public interface IScreen
    {
        /// <summary>How many points can be read together.</summary>
        int Slots { get; }

        /// <summary>
        /// Reads the colour (0-255) at each point, given as fractions of the picture.
        /// Points that could not be read stay null. Never more than Slots points.
        /// </summary>
        Task<byte[][]> Read((double X, double Y)[] points);
    }

    /// <summary>Samples the screen edges and builds the packets for the ESP32.</summary>
    public sealed class Edges
    {
        // Same order as in the packet
        public const int Top = 0, Right = 1, Bottom = 2, Left = 3;

        // How far from the edge to read. Further in when the outer part is a black bar.
        static readonly double[] Insets = { .05, .15, .25 };
        const int Dark = 6;           // brighter than this is picture, not a black bar
        const int ProbeEvery = 20;    // reads of a side between checks whether its black bar is gone
        static readonly int[] Samples = { 8, 5, 8, 5 };

        readonly int[] inset = new int[4], untilProbe = new int[4];
        readonly byte[][][] colours = new byte[4][][];

        /// <summary>Chooses which sides are read. Sides without LEDs would only slow down the others.</summary>
        public void Use(bool[] sides)
        {
            for (int side = 0; side < 4; side++)
            {
                if (sides[side] == (colours[side] != null)) continue;
                colours[side] = sides[side] ? Blank(Samples[side]) : null;
                inset[side] = 0;
            }
        }

        public bool Uses(int side) => colours[side] != null;

        public async Task Update(IScreen screen, int side)
        {
            if (inset[side] > 0 && --untilProbe[side] <= 0)
            {
                untilProbe[side] = ProbeEvery;
                byte[][] outer = await Read(screen, side, 0).ConfigureAwait(false);
                if (HasPicture(outer))
                {
                    inset[side] = 0;
                    Keep(side, outer);
                    return;
                }
            }

            byte[][] found = await Read(screen, side, inset[side]).ConfigureAwait(false);
            while (IsBar(found) && inset[side] < Insets.Length - 1)
            {
                inset[side]++;
                untilProbe[side] = ProbeEvery;
                found = await Read(screen, side, inset[side]).ConfigureAwait(false);
            }
            Keep(side, found);
        }

        /// <summary>"AG", version, samples on the top, right, bottom and left, then R G B for each.</summary>
        public byte[] Packet()
        {
            int total = 0;
            for (int side = 0; side < 4; side++) total += colours[side]?.Length ?? 0;
            var packet = new byte[7 + total * 3];
            packet[0] = (byte)'A';
            packet[1] = (byte)'G';
            packet[2] = 1;
            int at = 7;
            for (int side = 0; side < 4; side++)
            {
                if (colours[side] == null) continue;
                packet[3 + side] = (byte)colours[side].Length;
                foreach (byte[] colour in colours[side])
                {
                    Array.Copy(colour, 0, packet, at, 3);
                    at += 3;
                }
            }
            return packet;
        }

        static async Task<byte[][]> Read(IScreen screen, int side, int insetIndex)
        {
            int count = Samples[side];
            double depth = Insets[insetIndex];
            var found = new byte[count][];
            for (int start = 0; start < count; start += screen.Slots)
            {
                var points = new (double, double)[Math.Min(screen.Slots, count - start)];
                for (int i = 0; i < points.Length; i++)
                {
                    double along = (start + i + .5) / count;
                    points[i] = side == Top ? (along, depth) : side == Bottom ? (along, 1 - depth)
                        : side == Left ? (depth, along) : (1 - depth, along);
                }
                byte[][] part = await screen.Read(points).ConfigureAwait(false);
                Array.Copy(part, 0, found, start, points.Length);
            }
            return found;
        }

        // A point that could not be read keeps its last colour.
        void Keep(int side, byte[][] found)
        {
            for (int i = 0; i < found.Length; i++) if (found[i] != null) colours[side][i] = found[i];
        }

        static bool HasPicture(byte[][] found)
        {
            foreach (byte[] c in found) if (c != null && Math.Max(c[0], Math.Max(c[1], c[2])) > Dark) return true;
            return false;
        }

        static bool IsBar(byte[][] found) => Array.Exists(found, c => c != null) && !HasPicture(found);

        static byte[][] Blank(int count)
        {
            var blank = new byte[count][];
            for (int i = 0; i < count; i++) blank[i] = new byte[3];
            return blank;
        }
    }
}
