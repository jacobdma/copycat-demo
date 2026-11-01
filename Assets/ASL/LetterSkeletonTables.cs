namespace Asl
{
    /// <summary>
    /// OpenCV's anti-aliased line and circle shapes, measured from cv2.line and cv2.circle. The
    /// letter model was trained on OpenCV's drawing, and a simpler approximation changed its answers.
    /// </summary>
    static class LetterSkeletonTables
    {
        // Line coverage by distance from the line along its minor axis, from 0 to 2 pixels.
        public static readonly float[] LineProfile =
        {
            0.9453f, 0.9442f, 0.9398f, 0.9327f, 0.9229f, 0.912f, 0.8959f, 0.8771f,
            0.8566f, 0.8288f, 0.7981f, 0.77f, 0.732f, 0.6887f, 0.6502f, 0.6018f,
            0.559f, 0.5149f, 0.4664f, 0.4236f, 0.3816f, 0.3363f, 0.2977f, 0.2634f,
            0.2344f, 0.1951f, 0.1675f, 0.1417f, 0.1186f, 0.0961f, 0.0792f, 0.0668f,
            0.0552f, 0.0442f, 0.0328f, 0.0265f, 0.0038f, 0f, 0f, 0f,
            0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f,
        };

        // Square circle coverage masks, flattened row by row.
        public static readonly float[] Circle2 =
        {
            0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f,
            0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f,
            0f, 0f, 0f, 0.2667f, 1f, 0.2902f, 0f, 0f, 0f,
            0f, 0f, 0.2824f, 1f, 1f, 1f, 0.2824f, 0f, 0f,
            0f, 0.2745f, 1f, 1f, 1f, 1f, 1f, 0.2824f, 0f,
            0f, 0.0157f, 0.3098f, 1f, 1f, 1f, 0.3098f, 0.0157f, 0f,
            0f, 0f, 0f, 0.2902f, 1f, 0.2902f, 0f, 0f, 0f,
            0f, 0f, 0f, 0.0157f, 0f, 0.0157f, 0f, 0f, 0f,
            0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f,
        };

        public static readonly float[] Circle3 =
        {
            0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f,
            0f, 0f, 0f, 0f, 0.0549f, 0.2078f, 0.0549f, 0f, 0f, 0f, 0f,
            0f, 0f, 0f, 0.2941f, 1f, 1f, 1f, 0.3137f, 0f, 0f, 0f,
            0f, 0f, 0.3922f, 1f, 1f, 1f, 1f, 1f, 0.3961f, 0f, 0f,
            0f, 0.1686f, 0.8431f, 1f, 1f, 1f, 1f, 1f, 0.8392f, 0.1686f, 0f,
            0f, 0.2078f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 0.2118f, 0f,
            0f, 0.1529f, 0.8431f, 1f, 1f, 1f, 1f, 1f, 0.8431f, 0.1529f, 0f,
            0f, 0f, 0.4f, 1f, 1f, 1f, 1f, 1f, 0.4f, 0f, 0f,
            0f, 0f, 0f, 0.298f, 1f, 1f, 1f, 0.3137f, 0f, 0f, 0f,
            0f, 0f, 0f, 0f, 0.0549f, 0.2118f, 0.0549f, 0f, 0f, 0f, 0f,
            0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f,
        };
    }
}
