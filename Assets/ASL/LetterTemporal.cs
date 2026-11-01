using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Asl
{
    /// <summary>Removes landmark jitter without lagging real movement. Port of smoothing.py (1-euro filter).</summary>
    public sealed class OneEuroFilter
    {
        const float MinCutoff = 0.8f;
        const float Beta = 0.02f;
        const float DerivativeCutoff = 1f;

        Vector2[] m_Previous;
        Vector2[] m_PreviousDerivative;
        double m_PreviousTime;

        public void Reset() => m_Previous = null;

        public Vector2[] Filter(Vector2[] points, double time)
        {
            if (m_Previous == null)
            {
                m_Previous = (Vector2[])points.Clone();
                m_PreviousDerivative = new Vector2[points.Length];
                m_PreviousTime = time;
                return (Vector2[])points.Clone();
            }

            var dt = Mathf.Clamp((float)(time - m_PreviousTime), 1e-3f, 1f);
            m_PreviousTime = time;
            var derivativeAlpha = Alpha(DerivativeCutoff, dt);
            var result = new Vector2[points.Length];

            for (var i = 0; i < points.Length; i++)
            {
                var derivative = (points[i] - m_Previous[i]) / dt;
                var smoothed = Vector2.Lerp(m_PreviousDerivative[i], derivative, derivativeAlpha);
                var alpha = Alpha(MinCutoff + Beta * smoothed.magnitude, dt);
                result[i] = Vector2.Lerp(m_Previous[i], points[i], alpha);
                m_Previous[i] = result[i];
                m_PreviousDerivative[i] = smoothed;
            }

            return result;
        }

        static float Alpha(float cutoff, float dt) => 1f / (1f + 1f / (2f * Mathf.PI * cutoff) / dt);
    }

    /// <summary>
    /// Detects the movements of J and Z, which a single-frame model cannot see. Based on motion.py,
    /// measured in hand widths over a time window. It differs in three ways: the handshape must fill
    /// most of the window, but not all of it, because the label wanders mid-gesture; corners use
    /// hysteresis, so slow movements still count; and the J hook is measured over the later part of
    /// the descent, because a J can end at its lowest point.
    /// </summary>
    public sealed class LetterMotionTracker
    {
        const double HistorySeconds = 1.5;
        const double MinimumSeconds = 0.4;
        const int MinimumFrames = 6;
        const float MovingThresholdPerFrameAt30Fps = 0.035f;
        const float ShapeFraction = 0.6f;
        const float JMinDescent = 0.30f;
        const float JMinHook = 0.15f;
        const int ZMinCorners = 2;
        const float ZMinHorizontal = 0.25f;
        const float ZCornerHysteresis = 0.08f;
        const int SmoothingFrames = 5;
        const int Wrist = 0;
        const int IndexTip = 8;
        const int PinkyTip = 20;
        const int UnlockFrames = 5;
        const string JShapes = "ij";
        const string ZShapes = "dzgx";

        string m_LockedShapes;
        int m_FramesOutOfShape;
        readonly List<(Vector2[] points, double time, char label, float size)> m_Frames = new List<(Vector2[], double, char, float)>();

        public void Reset()
        {
            m_Frames.Clear();
            m_LockedShapes = null;
        }

        /// <summary>
        /// Call after a movement commits. Detection stays off until the hand leaves that shape, so
        /// moving out of a J or Z cannot count as another one.
        /// </summary>
        public void Lock(char letter)
        {
            m_Frames.Clear();
            m_LockedShapes = letter == 'j' ? JShapes : ZShapes;
            m_FramesOutOfShape = 0;
        }

        public void Update(Vector2[] pointsPx, double time, char label)
        {
            if (m_LockedShapes != null)
            {
                m_FramesOutOfShape = m_LockedShapes.IndexOf(label) >= 0 ? 0 : m_FramesOutOfShape + 1;
                if (m_FramesOutOfShape >= UnlockFrames)
                {
                    m_LockedShapes = null;
                    m_Frames.Clear();
                }
            }

            var min = pointsPx[0];
            var max = pointsPx[0];
            foreach (var point in pointsPx)
            {
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }

            var size = Mathf.Max(max.x - min.x, max.y - min.y);
            if (size <= 0f)
                return;

            // Raw pixels are kept. Dividing each frame by its own size would turn size jitter into movement.
            m_Frames.Add(((Vector2[])pointsPx.Clone(), time, label, size));

            while (m_Frames.Count > 0 && time - m_Frames[0].time > HistorySeconds)
                m_Frames.RemoveAt(0);
        }

        public bool IsMoving()
        {
            var count = m_Frames.Count;
            if (count < 2)
                return false;

            var first = Mathf.Max(0, count - 4);
            var distance = 0f;
            for (var i = first + 1; i < count; i++)
                distance += Vector2.Distance(m_Frames[i].points[Wrist], m_Frames[i - 1].points[Wrist]) / m_Frames[i].size;

            var seconds = (float)(m_Frames[count - 1].time - m_Frames[first].time);
            return seconds > 0f && distance / seconds / 30f > MovingThresholdPerFrameAt30Fps;
        }

        /// <summary>Returns 'j' or 'z' once that movement has been completed, otherwise null.</summary>
        public char? Detect()
        {
            if (m_LockedShapes != null)
                return null;

            var count = m_Frames.Count;
            if (count < MinimumFrames || m_Frames[count - 1].time - m_Frames[0].time < MinimumSeconds)
                return null;

            if (ShapeShare(ZShapes) >= ShapeFraction && IsZ(Track(IndexTip)))
                return 'z';
            if (ShapeShare(JShapes) >= ShapeFraction && IsJ(Track(PinkyTip)))
                return 'j';
            return null;
        }

        float ShapeShare(string shapes)
        {
            var matches = 0;
            foreach (var frame in m_Frames)
            {
                if (shapes.IndexOf(frame.label) >= 0)
                    matches++;
            }

            return matches / (float)m_Frames.Count;
        }

        Vector2[] Track(int landmark)
        {
            var count = m_Frames.Count;
            var sizes = new float[count];
            for (var i = 0; i < count; i++)
                sizes[i] = m_Frames[i].size;
            System.Array.Sort(sizes);
            var handSize = sizes[count / 2];

            var track = new Vector2[count];
            for (var i = 0; i < count; i++)
            {
                var sum = Vector2.zero;
                for (var offset = -SmoothingFrames / 2; offset <= SmoothingFrames / 2; offset++)
                    sum += m_Frames[Mathf.Clamp(i + offset, 0, count - 1)].points[landmark];
                track[i] = sum / SmoothingFrames / handSize;
            }

            return track;
        }

        // A drop in y-down coordinates, then sideways travel during the lower half of that drop.
        static bool IsJ(Vector2[] track)
        {
            var top = 0;
            var lowest = 0;
            for (var i = 0; i < track.Length; i++)
            {
                if (track[i].y > track[lowest].y)
                    lowest = i;
            }

            for (var i = 0; i < lowest; i++)
            {
                if (track[i].y < track[top].y)
                    top = i;
            }

            var descent = track[lowest].y - track[top].y;
            if (descent < JMinDescent)
                return false;

            var halfway = track[top].y + 0.5f * descent;
            var start = top;
            while (start < track.Length - 1 && track[start].y < halfway)
                start++;

            var minX = track[start].x;
            var maxX = track[start].x;
            for (var i = start; i < track.Length; i++)
            {
                minX = Mathf.Min(minX, track[i].x);
                maxX = Mathf.Max(maxX, track[i].x);
            }

            return maxX - minX >= JMinHook;
        }

        // Counts sideways direction changes once the hand has come back by at least the hysteresis.
        static bool IsZ(Vector2[] track)
        {
            var minX = track[0].x;
            var maxX = track[0].x;
            var pivot = track[0].x;
            var direction = 0;
            var corners = 0;

            foreach (var point in track)
            {
                minX = Mathf.Min(minX, point.x);
                maxX = Mathf.Max(maxX, point.x);

                if (direction == 0)
                {
                    if (Mathf.Abs(point.x - pivot) >= ZCornerHysteresis)
                    {
                        direction = point.x > pivot ? 1 : -1;
                        pivot = point.x;
                    }
                }
                else if ((point.x - pivot) * direction > 0f)
                {
                    pivot = point.x;
                }
                else if (Mathf.Abs(point.x - pivot) >= ZCornerHysteresis)
                {
                    corners++;
                    direction = -direction;
                    pivot = point.x;
                }
            }

            return corners >= ZMinCorners && maxX - minX >= ZMinHorizontal;
        }
    }

    /// <summary>
    /// Turns per-frame letters into spelled text. A letter commits after staying on top for
    /// CommitFrames frames with a still hand. Repeats need the repeat key or the hand leaving the frame.
    /// </summary>
    public sealed class SpellingBuffer
    {
        public const int CommitFrames = 10;
        public const float CommitConfidence = 0.65f;
        const double ReplaceSeconds = 1.5;

        readonly StringBuilder m_Text = new StringBuilder();
        char? m_Candidate;
        char? m_LastCommitted;
        int m_Streak;
        double m_LastCommitTime;

        public string Text => m_Text.ToString();
        public float Progress => Mathf.Min(m_Streak / (float)CommitFrames, 1f);

        /// <summary>Returns the letter when one is committed on this frame, otherwise null.</summary>
        public char? Update(char? letter, float confidence, bool moving, double time = 0.0)
        {
            if (letter == null)
            {
                m_Candidate = null;
                m_LastCommitted = null;
                m_Streak = 0;
                return null;
            }

            if (moving)
            {
                m_Streak = 0;
                return null;
            }

            if (letter != m_Candidate)
            {
                m_Candidate = letter;
                m_Streak = 1;
            }
            else
            {
                m_Streak++;
            }

            // Not an exact frame match: confidence may still be climbing when the hold first completes.
            if (m_Streak < CommitFrames || confidence < CommitConfidence || letter == m_LastCommitted)
                return null;

            // A signed T drifts between A and T readings, so they count as one held letter.
            if (m_LastCommitted == 't' && letter == 'a')
                return null;
            if (m_LastCommitted == 'a' && letter == 't' && m_Text.Length > 0)
                m_Text.Length--;

            m_Text.Append(char.ToUpperInvariant(letter.Value));
            m_LastCommitted = letter;
            m_LastCommitTime = time;
            return letter;
        }

        /// <summary>
        /// Commits J or Z at the end of its movement. The signer holds the handshape first, which
        /// can already have committed I or D, so a recent matching letter is replaced.
        /// </summary>
        public void CommitMotion(char letter, char shape, double time)
        {
            var replaceable = letter == 'j' ? "I" : "DGX";
            if (m_Text.Length > 0 && time - m_LastCommitTime <= ReplaceSeconds && replaceable.IndexOf(m_Text[m_Text.Length - 1]) >= 0)
                m_Text.Length--;

            m_Text.Append(char.ToUpperInvariant(letter));
            m_LastCommitTime = time;
            m_Candidate = shape;
            m_LastCommitted = shape;
            m_Streak = 0;
        }

        public void Repeat()
        {
            if (m_Text.Length > 0 && m_Text[m_Text.Length - 1] != ' ')
                m_Text.Append(m_Text[m_Text.Length - 1]);
        }

        public void Space()
        {
            if (m_Text.Length > 0 && m_Text[m_Text.Length - 1] != ' ')
                m_Text.Append(' ');
            m_LastCommitted = null;
        }

        public void Backspace()
        {
            if (m_Text.Length > 0)
                m_Text.Length--;
            m_LastCommitted = null;
        }

        public void Clear()
        {
            m_Text.Clear();
            m_LastCommitted = null;
        }
    }
}
