using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WallpaperChanger
{
    public enum AppTheme { Light, Dark }

    // WinForms ships no dark mode, so the palette is applied by hand.
    //
    // Light  = "system default". Controls keep their native rendering and
    //          SystemColors, so the app looks exactly like it always did.
    // Dark   = forced palette. Native button / menu rendering cannot be
    //          tinted through BackColor, so in dark mode buttons switch to
    //          FlatStyle.Flat and menus get a custom renderer.
    //
    // A control can opt into a semantic colour by setting its Tag to one of
    // the Role* constants below; everything else gets the plain foreground.
    // Controls that implement IThemed paint themselves and get an
    // ApplyTheme() callback instead.
    //
    // Token values are NOT copied from the design handoff's sRGB table --
    // that table is wrong (accent off by 22/255, ok off by 28/255). They
    // were measured by reading the actually-rendered sRGB bytes out of the
    // prototype in Chromium. See design/redesign-plan.md section 2.
    public static class Theme
    {
        public const string RoleMuted = "wc:muted";        // secondary text on bg / surface
        public const string RoleMutedStrong = "wc:mutedstrong"; // secondary text on a stained plane
        public const string RoleAccent = "wc:accent";      // filled primary button
        public const string RoleAccentText = "wc:accenttext"; // coloured label text
        public const string RoleIcon = "wc:icon";          // fully owner-drawn button
        public const string RoleCard = "wc:card";          // surface card
        public const string RoleWarn = "wc:warn";          // danger / unavailable
        public const string RoleOk = "wc:ok";              // healthy / rotating

        // ---- geometry (logical px at 96 DPI, scale by DpiScale) ----------

        // Window: 948 = rail 184 + content 764, and the content is
        // 22px page margins around a 720px card whose 18px padding leaves
        // the 684px body every page is laid out against. Smaller rail, same
        // body geometry, so every card placement still lands exactly.
        public const int WindowW = 948;
        public const int WindowH = 668;
        // Narrower than the design width the fixed-coordinate body is built
        // for, so the window cannot be shrunk any further.
        public const int WindowMinW = 948;
        public const int WindowMinH = 620;

        public const int TitleBarH = 46;
        public const int RailW = 184;
        public const int StatusBarH = 46;

        public const int PadTop = 22;
        public const int PadX = 22;
        public const int PadBottom = 16;
        public const int GapCard = 12;
        public const int CardPad = 18;
        // The overview's rotation strip is a deliberately lighter rail: one
        // caption + one field per column, 13px top/bottom and 16px sides.
        public const int GapCtl = 10;

        public const int RadWindow = 12;
        public const int RadCard = 14;
        public const int RadRailCard = 12;
        public const int RadBtn = 10;
        public const int RadBtnSm = 8;
        public const int RadInput = 10;
        public const int RadSeg = 10;
        public const int RadSegItem = 7;
        public const int RadRailItem = 9;
        public const int RadMenu = 8;
        public const int RadTile = 10;
        public const int RadBadge = 6;
        public const int RadKbd = 6;

        public const int BtnH = 38;
        public const int BtnSmallH = 30;
        public const int InputH = 38;
        public const int SwitchW = 40;
        public const int SwitchH = 22;
        public const int SwitchKnob = 16;
        public const int RailItemH = 42;
        public const int SegItemH = 28;
        public const int KbdH = 34;

        public const int WeightRegular = 400;
        public const int WeightSemiBold = 600;
        public const int WeightBold = 700;
        public const int KbdMinW = 104;
        public const int BadgeSize = 19;
        public const int HelpTocItemH = 36;
        public const int MenuItemH = 36;
        public const int MenuW = 246;
        public const int WinBtnSize = 46;
        public const int HelpTocW = 190;

        // ---- font sizes (points at 96 DPI) -------------------------------

        public const float FsPreviewName = 20f;
        public const float FsPageTitle = 20f;
        public const float FsRailCount = 19f;
        public const float FsCardTitle = 13.5f;
        public const float FsBody = 13.5f;
        public const float FsBodySm = 13f;
        public const float FsSub = 12.5f;
        public const float FsCardNote = 12f;
        // The text inside a drop-down field. A size below the 12.5px captions
        // and labels around it: a control that carries one short value should
        // not shout louder than the caption above it.
        public const float FsDropDown = 12f;
        public const float FsCap = 11.5f;
        public const float FsMono = 11f;
        public const float FsMonoSm = 11.5f;
        public const float FsTileName = 10.5f;
        public const float FsStatNum = 18f;
        public const float FsHelpH3 = 16f;

        // ---- palette -----------------------------------------------------

        public static AppTheme Current { get; private set; } = AppTheme.Light;
        public static bool IsDark { get { return Current == AppTheme.Dark; } }

        public static Color FormBack { get; private set; }   // bg
        public static Color Surface { get; private set; }    // surface
        public static Color Fore { get; private set; }       // fg
        public static Color ForeMuted { get; private set; }  // muted

        // Secondary text that sits on a *stained* plane (Subtle / Hover /
        // Selected). ForeMuted only clears 4.5:1 against FormBack and
        // Surface; on the stained planes it drops to 4.27 / 4.05 / 2.98
        // (light) and 4.47 / 4.96 / 4.03 (dark). Derived as
        // oklch(fg 36% + muted 64%) so one formula serves both themes.
        public static Color MutedStrong { get; private set; }
        public static Color Warn { get; private set; }
        public static Color Ok { get; private set; }
        public static Color Accent { get; private set; }      // solid (filled button)
        public static Color AccentText { get; private set; }  // accent (text / icons)
        public static Color AccentFore { get; private set; }
        public static Color Solid { get; private set; }
        public static Color SolidHover { get; private set; }
        public static Color SolidActive { get; private set; }
        public static Color Subtle { get; private set; }
        public static Color Hover { get; private set; }
        public static Color AccentSoft { get; private set; }
        public static Color AccentRing { get; private set; }
        public static Color DisabledText { get; private set; }
        public static Color DisabledBorder { get; private set; }
        public static Color CloseHover { get; private set; }
        public static Color FocusRing { get; private set; }

        public static Color InputBack { get; private set; }
        public static Color InputFore { get; private set; }
        public static Color GridBack { get; private set; }
        public static Color GridLine { get; private set; }
        public static Color Border { get; private set; }
        public static Color ButtonBack { get; private set; }
        public static Color ButtonFore { get; private set; }
        public static Color ButtonHover { get; private set; }
        public static Color MenuBack { get; private set; }
        public static Color MenuFore { get; private set; }
        public static Color MenuHover { get; private set; }
        public static Color MenuSeparator { get; private set; }
        public static Color TilePlaceholder { get; private set; }
        public static Color TileLabelBack { get; private set; }
        public static Color TileLabelFore { get; private set; }
        public static Color TileBorder { get; private set; }
        public static Color TileCheckBack { get; private set; }
        public static Color TileCheckBorder { get; private set; }
        public static Color TileCheckTick { get; private set; }

        // Persistent selected state: nav rail item, list row, checked tile.
        // Derived as oklch(bg 80% + fg 20%) in both themes, which puts it
        // one step further from the surface than Hover - the two palettes
        // layer in opposite directions, so this cannot be a single literal.
        public static Color Selected { get; private set; }

        // Active block of a SegmentedControl. The light theme reuses the
        // surface (white) on a subtle track; the dark theme needs a *lighter*
        // block (oklch surface 76% + fg 24%) because surface is darker than
        // subtle there. Reusing one formula for both makes the selection read
        // as sunken rather than raised.
        public static Color SegOn { get; private set; }

        // Track fill of a ToggleSwitch once hovered, and the soft wash a
        // danger button takes while hovered. Both come straight from the
        // prototype (.switch:hover / .btn-danger:hover).
        public static Color SwitchHover { get; private set; }
        public static Color WarnSoft { get; private set; }

        // Translucent layers (alpha carried in the Color).
        public static Color ThumbGradient { get; private set; } // filename scrim base
        public static Color CheckScrim { get; private set; }    // unchecked badge base
        public static Color NowPill { get; private set; }       // "now showing" pill
        public static Color Glass { get; private set; }         // tray menu glass

        static Theme()
        {
            Set(AppTheme.Light);
        }

        private static Color Rgb(int r, int g, int b) { return Color.FromArgb(r, g, b); }

        public static void Set(AppTheme t)
        {
            Current = t;
            // Visual world: "The Print Room" - a gallery wall / darkroom.
            // The wallpaper is the print; the window is its mat. The palette
            // is neutral plaster and ink so nothing competes with the picture,
            // and one warm "safelight" orange does every job that needs colour:
            // primary action, live state, current-print ring, switches, focus.
            if (t == AppTheme.Dark)
            {
                FormBack = Rgb(0x0F, 0x11, 0x13);       // darkroom wall
                Surface = Rgb(0x17, 0x1A, 0x1D);        // mount board
                Fore = Rgb(0xEC, 0xED, 0xEE);
                ForeMuted = Rgb(0x8F, 0x96, 0x9D);
                MutedStrong = Rgb(0xB6, 0xBC, 0xC2);
                Warn = Rgb(0xF2, 0x7A, 0x72);
                Ok = Rgb(0x5B, 0xBF, 0x8A);
                AccentText = Rgb(0xF2, 0xA6, 0x5A);
                // Safelight amber as a solid fill carries dark ink text
                // (9.1:1); white on amber would fall below 3:1.
                Solid = Rgb(0xF2, 0xA6, 0x5A);
                SolidHover = Rgb(0xFF, 0xB8, 0x6C);
                SolidActive = Rgb(0xD9, 0x8C, 0x42);
                Accent = Solid;
                AccentFore = Rgb(0x1E, 0x14, 0x08);
                Subtle = Rgb(0x1E, 0x22, 0x26);
                Hover = Rgb(0x23, 0x28, 0x2D);
                Selected = Rgb(0x29, 0x2E, 0x34);
                SegOn = Rgb(0x2E, 0x34, 0x3A);
                SwitchHover = Rgb(0x62, 0x6A, 0x72);
                WarnSoft = Rgb(0x35, 0x20, 0x1F);
                AccentSoft = Rgb(0x33, 0x25, 0x1A);
                AccentRing = Rgb(0x7A, 0x53, 0x27);
                DisabledText = Rgb(0x6D, 0x74, 0x7B);
                DisabledBorder = Rgb(0x22, 0x26, 0x2A);
                CloseHover = Rgb(0xC4, 0x2B, 0x1C);
                FocusRing = Rgb(0xF2, 0xA6, 0x5A);

                InputBack = Rgb(0x1E, 0x22, 0x26);
                InputFore = Fore;
                GridBack = Surface;
                GridLine = Rgb(0x2B, 0x30, 0x36);
                Border = Rgb(0x2B, 0x30, 0x36);
                ButtonBack = Surface;
                ButtonFore = Fore;
                ButtonHover = Hover;
                MenuBack = Surface;
                MenuFore = Fore;
                MenuHover = Hover;
                MenuSeparator = Border;
                TilePlaceholder = Rgb(0x1D, 0x21, 0x25);
                TileLabelBack = Surface;
                TileLabelFore = Fore;
                TileBorder = Border;
                TileCheckBack = Color.FromArgb(112, 0x0B, 0x0D, 0x10);
                TileCheckBorder = Color.FromArgb(232, 255, 255, 255);
                TileCheckTick = AccentFore;

                ThumbGradient = Color.FromArgb(214, 0x08, 0x0A, 0x0C);
                CheckScrim = Color.FromArgb(112, 0x0B, 0x0D, 0x10);
                NowPill = Color.FromArgb(170, 0x0B, 0x0D, 0x10);
                Glass = Color.FromArgb(168, 0x10, 0x12, 0x14);
            }
            else
            {
                FormBack = Rgb(0xF0, 0xF1, 0xEE);       // plaster wall
                Surface = Rgb(0xFB, 0xFB, 0xF9);        // warm white mount
                Fore = Rgb(0x17, 0x19, 0x1B);
                ForeMuted = Rgb(0x5F, 0x64, 0x69);
                MutedStrong = Rgb(0x45, 0x4A, 0x50);
                Warn = Rgb(0xB4, 0x23, 0x18);
                Ok = Rgb(0x1E, 0x7A, 0x4B);
                AccentText = Rgb(0xB5, 0x3D, 0x12);
                Solid = Rgb(0xB5, 0x3D, 0x12);
                SolidHover = Rgb(0x9C, 0x34, 0x10);
                SolidActive = Rgb(0x83, 0x2B, 0x0D);
                Accent = Solid;
                AccentFore = Color.White;
                Subtle = Rgb(0xE8, 0xE8, 0xE3);
                Hover = Rgb(0xE1, 0xE2, 0xDD);
                Selected = Rgb(0xD3, 0xD5, 0xCF);
                SegOn = Color.White;
                SwitchHover = Rgb(0x99, 0x9C, 0x98);
                WarnSoft = Rgb(0xFB, 0xE7, 0xE5);
                AccentSoft = Rgb(0xFB, 0xE9, 0xDF);
                AccentRing = Rgb(0xF0, 0xB4, 0x95);
                DisabledText = Rgb(0x98, 0x9B, 0x9C);
                DisabledBorder = Rgb(0xE6, 0xE6, 0xE2);
                CloseHover = Rgb(0xC4, 0x2B, 0x1C);
                FocusRing = Rgb(0xB5, 0x3D, 0x12);

                InputBack = Rgb(0xF4, 0xF4, 0xF1);
                InputFore = Fore;
                GridBack = Surface;
                GridLine = Rgb(0xDD, 0xDD, 0xD7);
                Border = Rgb(0xDD, 0xDD, 0xD7);
                ButtonBack = Surface;
                ButtonFore = Fore;
                ButtonHover = Hover;
                MenuBack = Surface;
                MenuFore = Fore;
                MenuHover = Subtle;
                MenuSeparator = Border;
                TilePlaceholder = Rgb(0xEB, 0xEB, 0xE6);
                TileLabelBack = Surface;
                TileLabelFore = Fore;
                TileBorder = Border;
                TileCheckBack = Color.FromArgb(107, 0x0B, 0x0D, 0x10);
                TileCheckBorder = Color.FromArgb(232, 255, 255, 255);
                TileCheckTick = Color.White;

                ThumbGradient = Color.FromArgb(214, 0x08, 0x0A, 0x0C);
                CheckScrim = Color.FromArgb(107, 0x0B, 0x0D, 0x10);
                NowPill = Color.FromArgb(166, 0x0B, 0x0D, 0x10);
                Glass = Color.FromArgb(168, 0x10, 0x12, 0x14);
            }
        }

        // ---- animated theme blend ---------------------------------------
        //
        // Both rooms of the gallery share every token, only their values
        // differ. Switching rooms used to replace all colours in one frame;
        // MainForm now snapshots the current palette, resolves the target via
        // Set(), and asks for a blended palette on each tick so the whole
        // window (self-painted controls and native ones alike) crosses over
        // together. Theme.Current flips immediately: the blend owns the paint
        // colours, not the preference.

        internal static ThemeState CaptureState()
        {
            return ThemeState.Capture();
        }

        internal static void ApplyState(ThemeState s)
        {
            if (s == null) return;
            FormBack = s.FormBack;
            Surface = s.Surface;
            Fore = s.Fore;
            ForeMuted = s.ForeMuted;
            MutedStrong = s.MutedStrong;
            Warn = s.Warn;
            Ok = s.Ok;
            Accent = s.Accent;
            AccentText = s.AccentText;
            AccentFore = s.AccentFore;
            Solid = s.Solid;
            SolidHover = s.SolidHover;
            SolidActive = s.SolidActive;
            Subtle = s.Subtle;
            Hover = s.Hover;
            AccentSoft = s.AccentSoft;
            AccentRing = s.AccentRing;
            DisabledText = s.DisabledText;
            DisabledBorder = s.DisabledBorder;
            CloseHover = s.CloseHover;
            FocusRing = s.FocusRing;
            InputBack = s.InputBack;
            InputFore = s.InputFore;
            GridBack = s.GridBack;
            GridLine = s.GridLine;
            Border = s.Border;
            ButtonBack = s.ButtonBack;
            ButtonFore = s.ButtonFore;
            ButtonHover = s.ButtonHover;
            MenuBack = s.MenuBack;
            MenuFore = s.MenuFore;
            MenuHover = s.MenuHover;
            MenuSeparator = s.MenuSeparator;
            TilePlaceholder = s.TilePlaceholder;
            TileLabelBack = s.TileLabelBack;
            TileLabelFore = s.TileLabelFore;
            TileBorder = s.TileBorder;
            TileCheckBack = s.TileCheckBack;
            TileCheckBorder = s.TileCheckBorder;
            TileCheckTick = s.TileCheckTick;
            Selected = s.Selected;
            SegOn = s.SegOn;
            SwitchHover = s.SwitchHover;
            WarnSoft = s.WarnSoft;
            ThumbGradient = s.ThumbGradient;
            CheckScrim = s.CheckScrim;
            NowPill = s.NowPill;
            Glass = s.Glass;
        }

        internal static void ApplyBlend(ThemeState a, ThemeState b, float t)
        {
            if (a == null || b == null) return;
            float k = t < 0f ? 0f : (t > 1f ? 1f : t);
            FormBack = Gfx.Mix(a.FormBack, b.FormBack, k);
            Surface = Gfx.Mix(a.Surface, b.Surface, k);
            Fore = Gfx.Mix(a.Fore, b.Fore, k);
            ForeMuted = Gfx.Mix(a.ForeMuted, b.ForeMuted, k);
            MutedStrong = Gfx.Mix(a.MutedStrong, b.MutedStrong, k);
            Warn = Gfx.Mix(a.Warn, b.Warn, k);
            Ok = Gfx.Mix(a.Ok, b.Ok, k);
            Accent = Gfx.Mix(a.Accent, b.Accent, k);
            AccentText = Gfx.Mix(a.AccentText, b.AccentText, k);
            AccentFore = Gfx.Mix(a.AccentFore, b.AccentFore, k);
            Solid = Gfx.Mix(a.Solid, b.Solid, k);
            SolidHover = Gfx.Mix(a.SolidHover, b.SolidHover, k);
            SolidActive = Gfx.Mix(a.SolidActive, b.SolidActive, k);
            Subtle = Gfx.Mix(a.Subtle, b.Subtle, k);
            Hover = Gfx.Mix(a.Hover, b.Hover, k);
            AccentSoft = Gfx.Mix(a.AccentSoft, b.AccentSoft, k);
            AccentRing = Gfx.Mix(a.AccentRing, b.AccentRing, k);
            DisabledText = Gfx.Mix(a.DisabledText, b.DisabledText, k);
            DisabledBorder = Gfx.Mix(a.DisabledBorder, b.DisabledBorder, k);
            CloseHover = Gfx.Mix(a.CloseHover, b.CloseHover, k);
            FocusRing = Gfx.Mix(a.FocusRing, b.FocusRing, k);
            InputBack = Gfx.Mix(a.InputBack, b.InputBack, k);
            InputFore = Gfx.Mix(a.InputFore, b.InputFore, k);
            GridBack = Gfx.Mix(a.GridBack, b.GridBack, k);
            GridLine = Gfx.Mix(a.GridLine, b.GridLine, k);
            Border = Gfx.Mix(a.Border, b.Border, k);
            ButtonBack = Gfx.Mix(a.ButtonBack, b.ButtonBack, k);
            ButtonFore = Gfx.Mix(a.ButtonFore, b.ButtonFore, k);
            ButtonHover = Gfx.Mix(a.ButtonHover, b.ButtonHover, k);
            MenuBack = Gfx.Mix(a.MenuBack, b.MenuBack, k);
            MenuFore = Gfx.Mix(a.MenuFore, b.MenuFore, k);
            MenuHover = Gfx.Mix(a.MenuHover, b.MenuHover, k);
            MenuSeparator = Gfx.Mix(a.MenuSeparator, b.MenuSeparator, k);
            TilePlaceholder = Gfx.Mix(a.TilePlaceholder, b.TilePlaceholder, k);
            TileLabelBack = Gfx.Mix(a.TileLabelBack, b.TileLabelBack, k);
            TileLabelFore = Gfx.Mix(a.TileLabelFore, b.TileLabelFore, k);
            TileBorder = Gfx.Mix(a.TileBorder, b.TileBorder, k);
            TileCheckBack = Gfx.Mix(a.TileCheckBack, b.TileCheckBack, k);
            TileCheckBorder = Gfx.Mix(a.TileCheckBorder, b.TileCheckBorder, k);
            TileCheckTick = Gfx.Mix(a.TileCheckTick, b.TileCheckTick, k);
            Selected = Gfx.Mix(a.Selected, b.Selected, k);
            SegOn = Gfx.Mix(a.SegOn, b.SegOn, k);
            SwitchHover = Gfx.Mix(a.SwitchHover, b.SwitchHover, k);
            WarnSoft = Gfx.Mix(a.WarnSoft, b.WarnSoft, k);
            ThumbGradient = Gfx.Mix(a.ThumbGradient, b.ThumbGradient, k);
            CheckScrim = Gfx.Mix(a.CheckScrim, b.CheckScrim, k);
            NowPill = Gfx.Mix(a.NowPill, b.NowPill, k);
            Glass = Gfx.Mix(a.Glass, b.Glass, k);
        }

        public static AppTheme FromConfig(string v)
        {
            return string.Equals(v, "dark", StringComparison.OrdinalIgnoreCase)
                ? AppTheme.Dark : AppTheme.Light;
        }

        public static string ToConfig(AppTheme t)
        {
            return t == AppTheme.Dark ? "dark" : "light";
        }

        // ---- fonts -------------------------------------------------------

        private static string uiFamily;
        private static string monoFamily;
        private static readonly Dictionary<string, Font> FontCache =
            new Dictionary<string, Font>();

        // Segoe UI Variable ships with Windows 11; Consolas is the safe
        // stand-in for Cascadia Mono. Both keep CJK coverage via GDI font
        // linking when drawn with TextRenderer.
        private static string ResolveFamily(string[] want, string fallback)
        {
            try
            {
                using (InstalledFontCollection col = new InstalledFontCollection())
                {
                    List<string> have = new List<string>();
                    foreach (FontFamily f in col.Families) have.Add(f.Name);
                    foreach (string w in want)
                    {
                        foreach (string h in have)
                        {
                            if (string.Equals(h, w, StringComparison.OrdinalIgnoreCase))
                                return h;
                        }
                    }
                }
            }
            catch { }
            return fallback;
        }

        private static string UiFamily
        {
            get
            {
                if (uiFamily == null)
                {
                    uiFamily = ResolveFamily(new string[] {
                        "Segoe UI Variable Text", "Segoe UI Variable Small",
                        "Segoe UI", "Microsoft YaHei UI" }, "Microsoft YaHei UI");
                }
                return uiFamily;
            }
        }

        // The resolved UI family name, for callers that build a Font themselves.
        // The form's own base font is the one that matters: every control that
        // does not paint itself inherits it, so it has to name the same family
        // the self-painted controls use.
        public static string UiFontFamilyName
        {
            get { return UiFamily; }
        }

        // Why a second family exists at all.
        //
        // The design renders most labels at font-weight:500/600. GDI cannot
        // synthesise those: CreateFont(..., 600, ...) on "Segoe UI Variable
        // Text" comes back as the Bold face (700), measured density 0.777
        // against the regular face's 0.555 - so every 600 label in the UI was
        // painted at 700 and the whole window read as heavy and flat, the
        // "看起来没有字重" complaint.
        //
        // Windows ships the intermediate faces as separate families. Naming
        // the face directly is what actually selects it: "Segoe UI Variable
        // Text Semibold" measures 0.662 and "Segoe UI Semibold" 0.653, both
        // clearly between regular and bold, which is what the prototype's 600
        // looks like.
        private static string uiFamilySemi;

        private static string UiFamilySemiBold
        {
            get
            {
                if (uiFamilySemi == null)
                {
                    uiFamilySemi = ResolveFamily(new string[] {
                        "Segoe UI Variable Text Semibold", "Segoe UI Semibold",
                        "Segoe UI Variable Display Semibold",
                        "Microsoft YaHei UI" }, UiFamily);
                }
                return uiFamilySemi;
            }
        }

        private static string MonoFamily
        {
            get
            {
                if (monoFamily == null)
                {
                    monoFamily = ResolveFamily(new string[] {
                        "Cascadia Mono", "Consolas", "Courier New" }, "Consolas");
                }
                return monoFamily;
            }
        }

        // pt is the 96-DPI design point size. Pass a control (or its
        // DeviceDpi) so the result is correct on 125% / 150% monitors.
        public static Font UiFont(Control c, float pt)
        {
            return UiFont(pt, WeightRegular, c == null ? 96 : c.DeviceDpi);
        }

        public static Font UiFont(Control c, float pt, int weight)
        {
            return UiFont(pt, weight, c == null ? 96 : c.DeviceDpi);
        }

        public static Font UiFont(float pt, FontStyle style, int dpi)
        {
            int weight = WeightRegular;
            if ((style & FontStyle.Bold) != 0) weight = WeightBold;
            return UiFont(pt, weight, dpi);
        }

        public static Font UiFont(float pt, int weight, int dpi)
        {
            float px = Math.Max(1f, pt * dpi / 96f);
            string key = "u" + px.ToString("0.##") + "|" + weight;
            lock (FontCache)
            {
                Font f;
                if (FontCache.TryGetValue(key, out f)) return f;
                f = CreateUiFont(UiFamily, px, weight);
                FontCache[key] = f;
                return f;
            }
        }

        public static Font MonoFont(Control c, float pt)
        {
            return MonoFont(pt, c == null ? 96 : c.DeviceDpi);
        }

        public static Font MonoFont(float pt, int dpi)
        {
            float px = Math.Max(1f, pt * dpi / 96f);
            string key = "m" + px.ToString("0.##");
            lock (FontCache)
            {
                Font f;
                if (FontCache.TryGetValue(key, out f)) return f;
                f = new Font(MonoFamily, px, FontStyle.Regular, GraphicsUnit.Pixel);
                FontCache[key] = f;
                return f;
            }
        }

        // Most UI text is regular (400) or semi-bold (600). The prototype uses
        // 700 so rarely that "bold" is remapped to 600 for UI labels and 700 is
        // only kept for the few places that explicitly ask for it. GDI+ lets a
        // FontStyle choose only between Regular and Bold, so intermediate
        // weights have to be created through GDI.
        private static Font CreateUiFont(string family, float px, int weight)
        {
            if (weight >= 700)
            {
                return new Font(family, px, FontStyle.Bold, GraphicsUnit.Pixel);
            }
            if (weight >= 600)
            {
                // The dedicated semibold face, not a synthetic bold: see
                // UiFamilySemiBold for the measurements behind this.
                Font semi = TryFamily(UiFamilySemiBold, px);
                if (semi != null) return semi;
                return new Font(family, px, FontStyle.Bold, GraphicsUnit.Pixel);
            }
            return new Font(family, px, FontStyle.Regular, GraphicsUnit.Pixel);
        }

        // A cache-safe construction: FontFamily throws when the face is not
        // installed, and that must not take the whole window down.
        private static Font TryFamily(string family, float px)
        {
            try
            {
                FontFamily ff = null;
                foreach (FontFamily cand in FontFamily.Families)
                {
                    if (string.Equals(cand.Name, family, StringComparison.OrdinalIgnoreCase))
                    {
                        ff = cand;
                        break;
                    }
                }
                if (ff == null) return null;
                return new Font(ff, px, FontStyle.Regular, GraphicsUnit.Pixel);
            }
            catch
            {
                return null;
            }
        }

        private const uint DEFAULT_CHARSET = 1;

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateFont(int nHeight, int nWidth,
            int nEscapement, int nOrientation, int fnWeight,
            [MarshalAs(UnmanagedType.Bool)] bool fdwItalic,
            [MarshalAs(UnmanagedType.Bool)] bool fdwUnderline,
            [MarshalAs(UnmanagedType.Bool)] bool fdwStrikeOut,
            uint fdwCharSet, uint fdwOutputPrecision, uint fdwClipPrecision,
            uint fdwQuality, uint fdwPitchAndFamily, string lpszFace);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        public static void ClearFontCache()
        {
            lock (FontCache)
            {
                foreach (Font f in FontCache.Values) { try { f.Dispose(); } catch { } }
                FontCache.Clear();
            }
        }

        // ---- applying the theme ------------------------------------------

        // Paint a whole window: the form itself, every child control
        // recursively, and the immersive title bar.
        public static void ApplyTo(Control root)
        {
            if (root == null) return;
            ApplyOne(root);
            foreach (Control c in root.Controls) ApplyTo(c);
        }

        private static void ApplyOne(Control c)
        {
            // Self-painting controls own their colours entirely.
            IThemed themed = c as IThemed;
            if (themed != null) { themed.ApplyTheme(); return; }

            // Icon buttons paint themselves; they only need the surrounding
            // surface colour, and must keep their owner-draw flags intact.
            if ((c.Tag as string) == RoleIcon)
            {
                c.BackColor = FormBack;
                return;
            }
            if ((c.Tag as string) == RoleCard)
            {
                c.BackColor = Surface;
                c.ForeColor = Fore;
                return;
            }
            if (c is Button) { ApplyButton((Button)c); return; }
            if (c is ComboBox)
            {
                c.BackColor = InputBack;
                c.ForeColor = InputFore;
                return;
            }
            if (c is TextBox)
            {
                c.BackColor = InputBack;
                c.ForeColor = InputFore;
                return;
            }
            if (c is PickerCanvas)
            {
                c.BackColor = FormBack;
                return;
            }
            if (c is Form)
            {
                c.BackColor = FormBack;
                c.ForeColor = Fore;
                Form f = (Form)c;
                // Owner-drawn windows have no system frame to tint.
                if (f.FormBorderStyle != FormBorderStyle.None) SetTitleBar(f);
                return;
            }
            c.BackColor = FormBack;
            c.ForeColor = RoleColor(c);
        }

        private static Color RoleColor(Control c)
        {
            string tag = c.Tag as string;
            if (tag == RoleMuted) return ForeMuted;
            if (tag == RoleMutedStrong) return MutedStrong;
            if (tag == RoleAccentText) return AccentText;
            if (tag == RoleWarn) return Warn;
            if (tag == RoleOk) return Ok;
            return Fore;
        }

        private static void ApplyButton(Button b)
        {
            string tag = b.Tag as string;
            bool accent = tag == RoleAccent;

            if (accent)
            {
                // Primary action: filled with the accent colour in both
                // themes, so it stays the visual anchor of the dialog.
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderSize = 0;
                b.BackColor = Accent;
                b.ForeColor = AccentFore;
                b.FlatAppearance.MouseOverBackColor = SolidHover;
                b.FlatAppearance.MouseDownBackColor = SolidActive;
                b.UseVisualStyleBackColor = false;
                return;
            }

            if (IsDark)
            {
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderSize = 1;
                b.FlatAppearance.BorderColor = Border;
                b.FlatAppearance.MouseOverBackColor = ButtonHover;
                b.FlatAppearance.MouseDownBackColor = Accent;
                b.BackColor = ButtonBack;
                b.ForeColor = ButtonFore;
                b.UseVisualStyleBackColor = false;
            }
            else
            {
                // Back to the untouched native look.
                b.FlatStyle = FlatStyle.Standard;
                b.FlatAppearance.BorderSize = 1;
                b.FlatAppearance.BorderColor = Color.Empty;
                b.BackColor = SystemColors.Control;
                b.ForeColor = SystemColors.ControlText;
                b.UseVisualStyleBackColor = true;
            }
        }

        // Right-click / tray menus are not in Controls, so they are themed
        // separately. The self-drawn ContextMenuStrip takes the palette itself.
        public static void ApplyMenuStrip(ContextMenuStrip menu)
        {
            if (menu == null) return;
            menu.ApplyTheme();
        }

        // Make the native title bar follow the theme (Windows 10 1903+ /
        // Windows 11). Silently ignored on older builds.
        private const uint DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

        [DllImport("dwmapi.dll", PreserveSig = false)]
        private static extern void DwmSetWindowAttribute(IntPtr hwnd, uint attr,
            ref int value, uint size);

        public static void SetTitleBar(Form f)
        {
            if (f == null || f.IsDisposed || !f.IsHandleCreated) return;
            try
            {
                int dark = IsDark ? 1 : 0;
                DwmSetWindowAttribute(f.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE,
                    ref dark, sizeof(uint));
            }
            catch
            {
                // older Windows without this attribute: the title bar simply
                // keeps its system colour.
            }
        }
    }

    // Plain snapshot of every palette token. Used by MainForm's theme blend:
    // capture the palette before a switch, resolve the target with Theme.Set,
    // then feed both snapshots to Theme.ApplyBlend() on each animation tick.
    internal sealed class ThemeState
    {
        public Color FormBack, Surface, Fore, ForeMuted, MutedStrong, Warn, Ok, Accent,
            AccentText, AccentFore, Solid, SolidHover, SolidActive, Subtle, Hover,
            AccentSoft, AccentRing, DisabledText, DisabledBorder, CloseHover, FocusRing,
            InputBack, InputFore, GridBack, GridLine, Border, ButtonBack, ButtonFore,
            ButtonHover, MenuBack, MenuFore, MenuHover, MenuSeparator, TilePlaceholder,
            TileLabelBack, TileLabelFore, TileBorder, TileCheckBack, TileCheckBorder,
            TileCheckTick, Selected, SegOn, SwitchHover, WarnSoft, ThumbGradient,
            CheckScrim, NowPill, Glass;

        public static ThemeState Capture()
        {
            ThemeState s = new ThemeState();
            s.FormBack = Theme.FormBack;
            s.Surface = Theme.Surface;
            s.Fore = Theme.Fore;
            s.ForeMuted = Theme.ForeMuted;
            s.MutedStrong = Theme.MutedStrong;
            s.Warn = Theme.Warn;
            s.Ok = Theme.Ok;
            s.Accent = Theme.Accent;
            s.AccentText = Theme.AccentText;
            s.AccentFore = Theme.AccentFore;
            s.Solid = Theme.Solid;
            s.SolidHover = Theme.SolidHover;
            s.SolidActive = Theme.SolidActive;
            s.Subtle = Theme.Subtle;
            s.Hover = Theme.Hover;
            s.AccentSoft = Theme.AccentSoft;
            s.AccentRing = Theme.AccentRing;
            s.DisabledText = Theme.DisabledText;
            s.DisabledBorder = Theme.DisabledBorder;
            s.CloseHover = Theme.CloseHover;
            s.FocusRing = Theme.FocusRing;
            s.InputBack = Theme.InputBack;
            s.InputFore = Theme.InputFore;
            s.GridBack = Theme.GridBack;
            s.GridLine = Theme.GridLine;
            s.Border = Theme.Border;
            s.ButtonBack = Theme.ButtonBack;
            s.ButtonFore = Theme.ButtonFore;
            s.ButtonHover = Theme.ButtonHover;
            s.MenuBack = Theme.MenuBack;
            s.MenuFore = Theme.MenuFore;
            s.MenuHover = Theme.MenuHover;
            s.MenuSeparator = Theme.MenuSeparator;
            s.TilePlaceholder = Theme.TilePlaceholder;
            s.TileLabelBack = Theme.TileLabelBack;
            s.TileLabelFore = Theme.TileLabelFore;
            s.TileBorder = Theme.TileBorder;
            s.TileCheckBack = Theme.TileCheckBack;
            s.TileCheckBorder = Theme.TileCheckBorder;
            s.TileCheckTick = Theme.TileCheckTick;
            s.Selected = Theme.Selected;
            s.SegOn = Theme.SegOn;
            s.SwitchHover = Theme.SwitchHover;
            s.WarnSoft = Theme.WarnSoft;
            s.ThumbGradient = Theme.ThumbGradient;
            s.CheckScrim = Theme.CheckScrim;
            s.NowPill = Theme.NowPill;
            s.Glass = Theme.Glass;
            return s;
        }
    }

    // Implemented by the self-painted controls in UiKit.cs. Theme.ApplyTo
    // calls ApplyTheme() and leaves the rest of the colouring to them.
    internal interface IThemed
    {
        void ApplyTheme();
    }

    // Small sun / moon button for the top-right corner of the main window.
    // The glyph shows where a click leads: a moon while the app is light
    // (click for dark), a sun while it is dark (click for light).
    internal sealed class ThemeToggleButton : Button, IThemed
    {
        private bool hover;

        public ThemeToggleButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.Opaque | ControlStyles.OptimizedDoubleBuffer, true);
            SetBounds(0, 0, 26, 26);
            TabStop = false;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Text = "";
        }

        public void ApplyTheme()
        {
            BackColor = Theme.FormBack;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            base.OnMouseEnter(e);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            base.OnMouseLeave(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            bool dark = Theme.IsDark;
            Color surface = Theme.FormBack;
            if (hover) surface = Theme.Hover;

            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush b = new SolidBrush(surface))
            {
                g.FillRectangle(b, ClientRectangle);
            }
            if (dark) DrawSun(g);
            else DrawMoon(g, surface);
        }

        private void DrawSun(Graphics g)
        {
            int cx = Width / 2;
            int cy = Height / 2;
            using (Pen p = new Pen(Color.FromArgb(255, 196, 78), 1.6f))
            {
                g.DrawEllipse(p, cx - 4.5f, cy - 4.5f, 9f, 9f);
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4.0;
                    float c = (float)Math.Cos(a);
                    float s = (float)Math.Sin(a);
                    g.DrawLine(p, cx + c * 7.2f, cy + s * 7.2f,
                        cx + c * 10f, cy + s * 10f);
                }
            }
        }

        // A disc with a surface-coloured disc bitten out of it.
        private void DrawMoon(Graphics g, Color surface)
        {
            int cx = Width / 2;
            int cy = Height / 2;
            using (SolidBrush ink = new SolidBrush(Color.FromArgb(72, 72, 96)))
            using (SolidBrush cut = new SolidBrush(surface))
            {
                g.FillEllipse(ink, cx - 6f, cy - 6.5f, 12f, 12f);
                g.FillEllipse(cut, cx - 1f, cy - 10f, 12f, 12f);
            }
        }
    }
}
