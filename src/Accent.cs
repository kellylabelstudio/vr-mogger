using System;
using System.Drawing;

namespace VRMogger
{
    internal static class Accent
    {
        internal static Color Mix(Color a, Color b, double t)
        {
            return Color.FromArgb((int)(a.R + (b.R-a.R)*t), (int)(a.G + (b.G-a.G)*t), (int)(a.B + (b.B-a.B)*t));
        }
        private static double Linear(double channel)
        {
            channel /= 255;
            return channel <= .04045 ? channel / 12.92 : Math.Pow((channel + .055) / 1.055, 2.4);
        }
        private static double Luminance(Color c) { return .2126 * Linear(c.R) + .7152 * Linear(c.G) + .0722 * Linear(c.B); }
        // Sample 12 by 8 points on demand. Prefer the strongest hue group over isolated highlights.
        internal static Color FromArtwork(Bitmap image)
        {
            double[] weight = new double[12], red = new double[12], green = new double[12], blue = new double[12];
            int best = 0, sum = 0;
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 12; x++)
                {
                    Color c = image.GetPixel((2*x+1)*image.Width/24, (2*y+1)*image.Height/16);
                    sum += (c.R+c.G+c.B)/3;
                    int high = Math.Max(c.R, Math.Max(c.G, c.B)), low = Math.Min(c.R, Math.Min(c.G, c.B));
                    if (high-low < 18 || high < 32) continue;
                    double w = (high-low) * (high / 255.0);
                    int bin = ((int)((c.GetHue()+15)/30)) % 12;
                    weight[bin] += w; red[bin] += w*c.R; green[bin] += w*c.G; blue[bin] += w*c.B;
                    if (weight[bin] > weight[best]) best = bin;
                }
            if (weight[best] == 0)
            { int tone = Math.Max(76, sum/96); return Color.FromArgb(tone,tone,tone); }
            double mass = weight[best];
            Color dominant = Color.FromArgb((int)(red[best]/mass),(int)(green[best]/mass),(int)(blue[best]/mass));
            return Luminance(dominant) < .15 ? Mix(dominant,Color.White,.22) : dominant;
        }
        internal static Color Ink(Color background) { return Luminance(background) > .179 ? Color.Black : Color.White; }
        internal static Color Legible(Color color, Color background)
        {
            double bg = Luminance(background);
            Color ink = Ink(background);
            for (int i = 0; i < 10; i++)
            {
                double c = Luminance(color);
                if ((Math.Max(c,bg)+.05)/(Math.Min(c,bg)+.05) >= 4.5) break;
                color = Mix(color, ink, .22);
            }
            return color;
        }
    }
}
