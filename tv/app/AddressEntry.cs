using System;

namespace Afterglow
{
    /// <summary>An IPv4 address entered with the arrow keys of a TV remote.</summary>
    public sealed class AddressEntry
    {
        readonly int[] parts = new int[4];
        bool typing;  // the next digit continues the number

        public int Selected { get; private set; } = 3;
        public int this[int i] => parts[i];
        public override string ToString() => string.Join(".", parts);

        public void Set(string address)
        {
            string[] words = address.Split('.');
            for (int i = 0; i < 4; i++) parts[i] = int.Parse(words[i]);
            typing = false;
        }

        /// <summary>False when the key means nothing here.</summary>
        public bool Press(string key)
        {
            if (key.Length == 1 && key[0] >= '0' && key[0] <= '9')
            {
                int value = (typing ? parts[Selected] * 10 : 0) + key[0] - '0';
                parts[Selected] = value > 255 ? key[0] - '0' : value;
                typing = true;
                return true;
            }
            typing = false;
            switch (key)
            {
                case "Left": Selected = Math.Max(0, Selected - 1); return true;
                case "Right": Selected = Math.Min(3, Selected + 1); return true;
                case "Up": parts[Selected] = (parts[Selected] + 1) % 256; return true;
                case "Down": parts[Selected] = (parts[Selected] + 255) % 256; return true;
                default: return false;
            }
        }
    }
}
