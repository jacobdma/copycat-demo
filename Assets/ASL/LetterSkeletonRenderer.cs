using UnityEngine;

namespace Asl
{
    /// <summary>
    /// Draws a hand as the coloured skeleton the letter model was trained on. Ported from
    /// preprocessing.py in punpuniacitizen's project: same fill, colours, stroke sizes and order.
    /// </summary>
    public static class LetterSkeletonRenderer
    {
        public const int InputSize = 96;

        const int CanvasSize = 192;
        const float HandFill = 0.7f;

        static readonly Color32 s_White = new Color32(224, 224, 224, 255);
        static readonly Color32 s_Red = new Color32(255, 48, 48, 255);
        static readonly Color32 s_Peach = new Color32(255, 229, 180, 255);
        static readonly Color32 s_Purple = new Color32(128, 64, 128, 255);
        static readonly Color32 s_Yellow = new Color32(255, 204, 0, 255);
        static readonly Color32 s_Green = new Color32(48, 255, 48, 255);
        static readonly Color32 s_Blue = new Color32(21, 101, 192, 255);
        static readonly Color32 s_Gray = new Color32(128, 128, 128, 255);

        static readonly (int a, int b, Color32 colour)[] s_Lines =
        {
            (0, 1, s_Gray), (0, 5, s_Gray), (0, 17, s_Gray), (5, 9, s_Gray), (9, 13, s_Gray), (13, 17, s_Gray),
            (1, 2, s_Peach), (2, 3, s_Peach), (3, 4, s_Peach),
            (5, 6, s_Purple), (6, 7, s_Purple), (7, 8, s_Purple),
            (9, 10, s_Yellow), (10, 11, s_Yellow), (11, 12, s_Yellow),
            (13, 14, s_Green), (14, 15, s_Green), (15, 16, s_Green),
            (17, 18, s_Blue), (18, 19, s_Blue), (19, 20, s_Blue),
        };

        static readonly Color32[] s_Points =
        {
            s_Red, s_Red, s_Peach, s_Peach, s_Peach, s_Red, s_Purple, s_Purple, s_Purple, s_Red, s_Yellow,
            s_Yellow, s_Yellow, s_Red, s_Green, s_Green, s_Green, s_Red, s_Blue, s_Blue, s_Blue,
        };

        /// <summary>Renders pixel-space landmarks to InputSize x InputSize RGB values from 0 to 255.</summary>
        public static float[] Render(Vector2[] pointsPx)
        {
            var points = ToCanvas(pointsPx);
            var canvas = new float[CanvasSize * CanvasSize * 3];

            foreach (var (a, b, colour) in s_Lines)
                DrawLine(canvas, points[a], points[b], colour);

            for (var i = 0; i < points.Length; i++)
            {
                DrawStamp(canvas, points[i], LetterSkeletonTables.Circle3, 11, s_White);
                DrawStamp(canvas, points[i], LetterSkeletonTables.Circle2, 9, s_Points[i]);
            }

            return Downsample(canvas);
        }

        // Centres the hand and scales its bounding box to HandFill of the canvas, keeping its aspect ratio.
        static Vector2Int[] ToCanvas(Vector2[] pointsPx)
        {
            var min = pointsPx[0];
            var max = pointsPx[0];
            foreach (var point in pointsPx)
            {
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }

            var extent = max - min;
            var boxSize = Mathf.Max(extent.x, extent.y) / HandFill;
            if (boxSize <= 0f)
                boxSize = 1f;
            var origin = min + 0.5f * extent - 0.5f * boxSize * Vector2.one;

            var result = new Vector2Int[pointsPx.Length];
            for (var i = 0; i < pointsPx.Length; i++)
            {
                var normalized = (pointsPx[i] - origin) / boxSize;
                result[i] = new Vector2Int(
                    (int)System.Math.Round(normalized.x * CanvasSize, System.MidpointRounding.ToEven),
                    (int)System.Math.Round(normalized.y * CanvasSize, System.MidpointRounding.ToEven));
            }

            return result;
        }

        // Steps along the longer axis and shades pixels across it, as OpenCV does.
        static void DrawLine(float[] canvas, Vector2Int start, Vector2Int end, Color32 colour)
        {
            var dx = end.x - start.x;
            var dy = end.y - start.y;
            var length = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy));
            if (length == 0)
                return;

            var profile = LetterSkeletonTables.LineProfile;
            var xIsMajor = Mathf.Abs(dx) >= Mathf.Abs(dy);
            for (var step = 0; step <= length; step++)
            {
                var t = step / (float)length;
                var x = start.x + dx * t;
                var y = start.y + dy * t;
                var minor = xIsMajor ? y : x;
                var major = Mathf.RoundToInt(xIsMajor ? x : y);
                var first = Mathf.FloorToInt(minor) - 1;

                for (var across = first; across <= first + 3; across++)
                {
                    var distance = Mathf.Abs(across - minor);
                    if (distance >= 2f)
                        continue;
                    var coverage = profile[(int)(distance / 2f * profile.Length)];
                    if (xIsMajor)
                        Blend(canvas, major, across, coverage, colour);
                    else
                        Blend(canvas, across, major, coverage, colour);
                }
            }
        }

        static void DrawStamp(float[] canvas, Vector2Int centre, float[] mask, int size, Color32 colour)
        {
            var offset = size / 2;
            for (var row = 0; row < size; row++)
            {
                for (var column = 0; column < size; column++)
                    Blend(canvas, centre.x + column - offset, centre.y + row - offset, mask[row * size + column], colour);
            }
        }

        static void Blend(float[] canvas, int x, int y, float coverage, Color32 colour)
        {
            if (coverage <= 0f || x < 0 || y < 0 || x >= CanvasSize || y >= CanvasSize)
                return;

            var index = (y * CanvasSize + x) * 3;
            canvas[index] += coverage * (colour.r - canvas[index]);
            canvas[index + 1] += coverage * (colour.g - canvas[index + 1]);
            canvas[index + 2] += coverage * (colour.b - canvas[index + 2]);
        }

        static float[] Downsample(float[] canvas)
        {
            var output = new float[InputSize * InputSize * 3];
            for (var y = 0; y < InputSize; y++)
            {
                for (var x = 0; x < InputSize; x++)
                {
                    for (var channel = 0; channel < 3; channel++)
                    {
                        var top = (2 * y * CanvasSize + 2 * x) * 3 + channel;
                        var bottom = top + CanvasSize * 3;
                        var mean = 0.25f * (canvas[top] + canvas[top + 3] + canvas[bottom] + canvas[bottom + 3]);
                        output[(y * InputSize + x) * 3 + channel] = Mathf.Round(mean);
                    }
                }
            }

            return output;
        }
    }
}
