using System;
using System.Drawing.Drawing2D;
using Svg;

namespace ApkShellext2
{
    public class VectorDrawableRender
    {
        public static GraphicsPath Convert2Path(string pathdata) {
            GraphicsPath path = new GraphicsPath(FillMode.Alternate);
            if (string.IsNullOrWhiteSpace(pathdata)) {
                return path;
            }
            try {
                Svg.Pathing.SvgPathSegmentList l = SvgPathBuilder.Parse(pathdata);
                if (l != null) {
                    foreach (Svg.Pathing.SvgPathSegment s in l) {
                        s.AddToPath(path);
                    }
                }
            } catch (Exception e) {
                Utility.Log(null, "VectorDrawable, d=" + pathdata, e.Message);
            }
            return path;
        }
    }
}
