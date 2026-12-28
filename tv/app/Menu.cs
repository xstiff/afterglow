using System;

namespace Afterglow
{
    /// <summary>What the remote's keys do on the settings screen, without any drawing.</summary>
    public sealed class Menu
    {
        public const int AddressRow = 0, AutostartRow = 1, SendRow = 2, SaverRow = 3, TestRow = 4;

        readonly int[] parts = new int[4];
        int[] before;
        bool typing;  // the next digit continues the number

        public int Row { get; private set; }
        public bool Editing { get; private set; }
        public int Part { get; private set; } = 3;
        public bool Autostart { get; set; } = true;
        public bool Send { get; set; } = true;
        public bool Saver { get; set; }  // send colours during the screen saver too
        public bool Testing { get; private set; }  // a test picture covers the screen
        public int Picture { get; private set; }

        public int this[int i] => parts[i];
        public string Address
        {
            get => string.Join(".", parts);
            set { string[] words = value.Split('.'); for (int i = 0; i < 4; i++) parts[i] = int.Parse(words[i]); }
        }

        public void Edit()
        {
            Row = AddressRow;
            Editing = true;
            typing = false;
            before = (int[])parts.Clone();
        }

        /// <summary>Returns what to send to the service, "" for nothing, or null when the key is not used here.</summary>
        public string Press(string key)
        {
            if (Editing) return PressEditing(key);
            if (Testing) return PressTesting(key);
            switch (key)
            {
                case "Up": Row = Math.Max(0, Row - 1); return "";
                case "Down": Row = Math.Min(TestRow, Row + 1); return "";
                case "Return":
                    if (Row == AddressRow) { Edit(); return ""; }
                    if (Row == AutostartRow) { Autostart = !Autostart; return "autostart=" + (Autostart ? "1" : "0"); }
                    if (Row == SaverRow) { Saver = !Saver; return "screensaver=" + (Saver ? "1" : "0"); }
                    if (Row == TestRow) { Testing = true; return ""; }
                    Send = !Send;
                    return "send=" + (Send ? "1" : "0");
                default: return null;
            }
        }

        string PressTesting(string key)
        {
            switch (key)
            {
                case "Left": Picture = (Picture + TestPicture.Count - 1) % TestPicture.Count; return "";
                case "Right":
                case "Return": Picture = (Picture + 1) % TestPicture.Count; return "";
                case "XF86Back":
                case "Escape": Testing = false; return "";
                default: return null;
            }
        }

        string PressEditing(string key)
        {
            if (key.Length == 1 && key[0] >= '0' && key[0] <= '9')
            {
                int value = (typing ? parts[Part] * 10 : 0) + key[0] - '0';
                parts[Part] = value > 255 ? key[0] - '0' : value;
                typing = true;
                return "";
            }
            typing = false;
            switch (key)
            {
                case "Left": Part = Math.Max(0, Part - 1); return "";
                case "Right": Part = Math.Min(3, Part + 1); return "";
                case "Up": parts[Part] = (parts[Part] + 1) % 256; return "";
                case "Down": parts[Part] = (parts[Part] + 255) % 256; return "";
                case "Return": Editing = false; return "address=" + Address;
                case "XF86Back":
                case "Escape": before.CopyTo(parts, 0); Editing = false; return "";
                default: return null;
            }
        }
    }
}
