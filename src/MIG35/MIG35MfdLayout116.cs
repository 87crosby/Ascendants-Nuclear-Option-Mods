// Source coordinates are in the stock 1024 x 512 Canvas, measured from its top left.
// The flight and engine pages are crops of the LIVE canvas, never redraws.
using System;

namespace MIG35.Runtime
{
    internal static class MIG35MfdLayout116
    {
        internal enum Page { Nav, Sys, Flt, Eng, Stat, Fuel, Count }
        internal enum Key { None, Home, Nav, Sys, Flt, Eng, Stat, Fuel, Prev, Next, Swap, Both, Dim, Brt }

        internal struct Cell
        {
            public readonly float X, Y, W, H;
            // Both 512 x 384 pages contain the same 0.7221767 horizontal
            // compression, cancelling the trapezoidal face's physical aspect.
            public float Aspect => W / (.7221767f * H);
            public Cell(float x, float y, float w, float h) { X=x; Y=y; W=w; H=h; }
            public void Fit(float width, float height, out float w, out float h)
            {
                w = Math.Min(width, height * Aspect);
                h = w / Aspect;
            }
        }

        internal static readonly Cell[] Crops = {
            new Cell(0, 0, 512, 384),
            new Cell(512, 0, 512, 384),
            new Cell(592, 257, 134, 124),   // BasicFlightInstrument
            new Cell(732, 190.5f, 218, 158), // two EngineTelemetry rows, just below the common divider
            new Cell(617, 4, 83, 136),      // SystemStatus
            new Cell(587, 140, 145, 115)    // StatusGauges, incl. full bar titles and TWR
        };

        // Pixel hit-testing uses the front of the button, in the tilted panel
        // frame. 0,0 is the centre of one MFD, positive Y is toward the HUD.
        const float HalfX = .20730f, HalfY = .11444f;
        static readonly Key[] Top    = { Key.Home, Key.Nav, Key.Sys, Key.Flt, Key.Eng, Key.Stat };
        static readonly Key[] Bottom = { Key.Prev, Key.Next, Key.Swap, Key.Both, Key.Dim, Key.Brt };
        static readonly Key[] Left   = { Key.Nav, Key.Sys, Key.Flt, Key.Eng };
        static readonly Key[] Right  = { Key.Stat, Key.Fuel, Key.Swap, Key.Home };
        internal static readonly Key[] Shortcuts = { Key.Sys, Key.Flt, Key.Eng, Key.Fuel };

        // Native leftButtons rectangles on the NAV page. Their four TMP labels
        // have no native click handlers. UVs are relative to the NAV face.
        internal static Key Glass(float u, float v)
        {
            float x = u * 512, y = (1 - v) * 384;
            if (x >= 79 && x <= 132.5f)
                for (int i=0; i<4; i++)
                    if (Math.Abs(y - (118.55f + 38.30f*i)) <= 12.5f) return Shortcuts[i];
            return Key.None;
        }

        internal static Key Hit(float x, float y)
        {
            if (Math.Abs(Math.Abs(y) - HalfY) <= .0105f)
            {
                for (int i=0; i<6; i++)
                    if (Math.Abs(x - .3916f * .76f * (i/5f-.5f)) <= .020f)
                        return (y>0 ? Top : Bottom)[i];
            }
            if (Math.Abs(Math.Abs(x) - HalfX) <= .012f)
            {
                for (int i=0; i<4; i++)
                    if (Math.Abs(y - .20788f * .70f * (.5f-i/3f)) <= .014f)
                        return (x<0 ? Left : Right)[i];
                if (Math.Abs(y + HalfY) <= .013f) return x<0 ? Key.Dim : Key.Brt;
            }
            return Key.None;
        }

        internal sealed class State
        {
            internal readonly Page[] View = { Page.Nav, Page.Sys };
            internal readonly int[] Light = { 4, 4 };  // 25, 50, 75, 100, 125, 150%
            internal void Press(int face, Key key)
            {
                switch (key)
                {
                    case Key.None: return;
                    case Key.Home: View[face] = face == 0 ? Page.Nav : Page.Sys; break;
                    case Key.Swap: var prev = View[0]; View[0] = View[1]; View[1] = prev; break;
                    case Key.Both: View[0] = Page.Nav; View[1] = Page.Sys; Light[0] = Light[1] = 4; break;
                    case Key.Prev:
                    case Key.Next:
                        int step = key == Key.Next ? 1 : -1;
                        View[face] = (Page)(((int)View[face] + step + (int)Page.Count) % (int)Page.Count);
                        break;
                    case Key.Dim: Light[face] = Math.Max(1, Light[face]-1); break;
                    case Key.Brt: Light[face] = Math.Min(6, Light[face]+1); break;
                    default: View[face] = (Page)((int)key - (int)Key.Nav); break;
                }
            }
        }
    }
}
