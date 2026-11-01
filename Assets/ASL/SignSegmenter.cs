using System.Collections.Generic;

namespace Asl
{
    /// <summary>
    /// Splits the live camera stream into one clip per sign. A clip starts when a hand appears
    /// and ends when hands have been gone briefly, or when it reaches the length limit.
    /// </summary>
    public sealed class SignSegmenter
    {
        public const double HandsGoneSeconds = 0.4;
        public const double MaxClipSeconds = 5.0;
        public const int MinFrames = 6;

        readonly List<float[]> m_Frames = new List<float[]>();
        double m_ClipStart;
        double m_LastHandTime;
        int m_FramesAtLastHand;

        public bool IsRecording => m_Frames.Count > 0;
        public int FrameCount => m_Frames.Count;

        /// <summary>Adds a frame. Returns a finished clip, or null while no clip is complete.</summary>
        public List<float[]> Add(float[] frame, bool handVisible, double time)
        {
            if (handVisible)
            {
                if (!IsRecording)
                    m_ClipStart = time;
                m_Frames.Add(frame);
                m_LastHandTime = time;
                m_FramesAtLastHand = m_Frames.Count;
                return time - m_ClipStart >= MaxClipSeconds ? Finish() : null;
            }

            if (!IsRecording)
                return null;

            // Keep short tracking dropouts, but they are trimmed if the hands really left.
            m_Frames.Add(frame);
            return time - m_LastHandTime >= HandsGoneSeconds ? Finish() : null;
        }

        /// <summary>Ends the current clip immediately, for example from a key press.</summary>
        public List<float[]> Finish()
        {
            if (m_FramesAtLastHand < m_Frames.Count)
                m_Frames.RemoveRange(m_FramesAtLastHand, m_Frames.Count - m_FramesAtLastHand);

            var clip = m_Frames.Count >= MinFrames ? new List<float[]>(m_Frames) : null;
            m_Frames.Clear();
            m_FramesAtLastHand = 0;
            return clip;
        }
    }
}
