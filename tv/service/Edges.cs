using System;
using System.Collections.Generic;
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
        const int ProbeEvery = 4;     // rounds of a side between checks whether its black bar is gone
        static readonly int[] Samples = { 6, 4, 6, 4 };  // more is finer but later, because a TV reads only a few at a time

        // rounds: how often a side was read completely. group: what is read next. bright: this round has picture.
        readonly int[] inset = new int[4], rounds = new int[4], group = new int[4];
        readonly bool[] bright = new bool[4], read = new bool[4];
        int turn;  // the side that is next
        readonly byte[][][] colours = new byte[4][][];

        /// <summary>Chooses which sides are read. Sides without LEDs would only slow down the others.</summary>
        public void Use(bool[] sides)
        {
            for (int side = 0; side < 4; side++)
            {
                if (sides[side] == (colours[side] != null)) continue;
                colours[side] = sides[side] ? Blank(Samples[side]) : null;
                inset[side] = rounds[side] = group[side] = 0;
                bright[side] = read[side] = false;
            }
        }

        public bool Uses(int side) => colours[side] != null;

        /// <summary>
        /// Reads the next few points, as many as the TV can at once, and moves on. The TV needs a pause
        /// for each, so sending after every step shows changes sooner than waiting for the whole picture.
        /// </summary>
        public async Task Step(IScreen screen)
        {
            for (int i = 0; i < 4 && !Uses(turn); i++) turn = (turn + 1) % 4;
            if (!Uses(turn)) return;
            int side = turn, count = Samples[side], groups = (count + screen.Slots - 1) / screen.Slots;
            turn = (turn + 1) % 4;

            // Even groups first, then odd ones, so a change shows along the whole side early on.
            int n = Math.Min(group[side], groups - 1), even = (groups + 1) / 2;
            byte[][] found = await Read(screen, side, inset[side], n < even ? n * 2 : (n - even) * 2 + 1, groups).ConfigureAwait(false);
            for (int i = 0; i < count; i++) if (found[i] != null) colours[side][i] = found[i];
            bright[side] |= HasPicture(found);
            read[side] |= Array.Exists(found, c => c != null);
            group[side] = n + 1;
            if (group[side] < groups) return;

            // The whole side was read: all dark may be a black bar, so look further in.
            if (read[side] && !bright[side] && inset[side] < Insets.Length - 1) inset[side]++;
            group[side] = 0;
            bright[side] = read[side] = false;
            rounds[side]++;
            if (inset[side] > 0 && rounds[side] % ProbeEvery == 0)
            {
                byte[][] outer = await Read(screen, side, 0, rounds[side] / ProbeEvery % groups, groups).ConfigureAwait(false);
                if (HasPicture(outer)) inset[side] = 0;
            }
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

        // Every groups-th point of a side, starting with the given one. The others stay null.
        static async Task<byte[][]> Read(IScreen screen, int side, int insetIndex, int first, int groups)
        {
            int count = Samples[side];
            double depth = Insets[insetIndex];
            var points = new List<(double, double)>();
            for (int i = first; i < count; i += groups)
            {
                double along = (i + .5) / count;
                points.Add(side == Top ? (along, depth) : side == Bottom ? (along, 1 - depth)
                    : side == Left ? (depth, along) : (1 - depth, along));
            }
            byte[][] part = await screen.Read(points.ToArray()).ConfigureAwait(false);
            var found = new byte[count][];
            for (int i = 0; i < part.Length; i++) found[first + i * groups] = part[i];
            return found;
        }

        static bool HasPicture(byte[][] found)
        {
            foreach (byte[] c in found) if (c != null && Math.Max(c[0], Math.Max(c[1], c[2])) > Dark) return true;
            return false;
        }

        static byte[][] Blank(int count)
        {
            var blank = new byte[count][];
            for (int i = 0; i < count; i++) blank[i] = new byte[3];
            return blank;
        }
    }
}
