using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace H2SHotspot
{
    /// <summary>Default grayscale palette.</summary>
    internal static class Theme
    {
        public static readonly Color Background = Color.FromArgb(0x18, 0x18, 0x18);
        public static readonly Color Surface = Color.FromArgb(0x24, 0x24, 0x24);
        public static readonly Color InputBack = Color.FromArgb(0x10, 0x10, 0x10);
        public static readonly Color ButtonBack = Color.FromArgb(0x36, 0x36, 0x36);
        public static readonly Color ButtonHover = Color.FromArgb(0x48, 0x48, 0x48);
        public static readonly Color Border = Color.FromArgb(0x58, 0x58, 0x58);
        public static readonly Color Text = Color.FromArgb(0xF0, 0xF0, 0xF0);
        public static readonly Color Muted = Color.FromArgb(0xB0, 0xB0, 0xB0);
        public static readonly Color Accent = Color.FromArgb(0x60, 0x60, 0x60);
        public static readonly Color Selection = Color.FromArgb(0x32, 0x32, 0x32);
        public static readonly Color Green = Color.FromArgb(0xF0, 0xF0, 0xF0);
        public static readonly Color Orange = Color.FromArgb(0xD0, 0xD0, 0xD0);
        public static readonly Color Red = Color.FromArgb(0xFF, 0xFF, 0xFF);
        public static readonly Color Stop = Color.FromArgb(0x42, 0x42, 0x42);

        public static void StyleButton(Button b)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = ButtonBack;
            b.ForeColor = Text;
            b.FlatAppearance.BorderColor = Border;
            b.FlatAppearance.MouseOverBackColor = ButtonHover;
            b.FlatAppearance.MouseDownBackColor = Selection;
        }

        public static void StyleTextBox(TextBox box)
        {
            box.BackColor = InputBack;
            box.ForeColor = Text;
            box.BorderStyle = BorderStyle.FixedSingle;
        }

        /// <summary>Applies background/text colors to everything not already explicitly colored.</summary>
        public static void Apply(Control root)
        {
            if (root is Form || root is Panel || root is TableLayoutPanel || root is FlowLayoutPanel || root is GroupBox)
                root.BackColor = Background;
            if (root is GroupBox)
                root.ForeColor = Muted;
            else if (root is Label label && label.ForeColor == SystemColors.ControlText)
                label.ForeColor = Text;
            foreach (Control child in root.Controls)
                Apply(child);
        }

        public static void ApplyDarkTitleBar(Form form)
        {
            if (!form.IsHandleCreated)
                return;
            int dark = 1;
            // DWMWA_USE_IMMERSIVE_DARK_MODE is 20 since Windows 11 22000, 19 on late Windows 10 builds.
            if (DwmSetWindowAttribute(form.Handle, 20, ref dark, sizeof(int)) != 0)
                DwmSetWindowAttribute(form.Handle, 19, ref dark, sizeof(int));
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        public sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
        {
            public DarkMenuRenderer() : base(new DarkColors()) { }

            private sealed class DarkColors : ProfessionalColorTable
            {
                public override Color ToolStripDropDownBackground => Background;
                public override Color MenuBorder => Border;
                public override Color MenuItemBorder => Accent;
                public override Color MenuItemSelected => Selection;
                public override Color MenuItemSelectedGradientBegin => Selection;
                public override Color MenuItemSelectedGradientEnd => Selection;
                public override Color MenuItemPressedGradientBegin => Surface;
                public override Color MenuItemPressedGradientMiddle => Surface;
                public override Color MenuItemPressedGradientEnd => Surface;
                public override Color ImageMarginGradientBegin => Background;
                public override Color ImageMarginGradientMiddle => Background;
                public override Color ImageMarginGradientEnd => Background;
                public override Color SeparatorDark => Border;
                public override Color SeparatorLight => Background;
            }
        }
    }
}
