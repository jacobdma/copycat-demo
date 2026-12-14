using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Asl
{
    /// <summary>
    /// The dark camera panel from the design: the live, mirrored webcam image clipped to the panel,
    /// with a stick-figure skeleton drawn over it. Positions inside the panel are in design points, y down.
    /// </summary>
    public sealed class CameraPanel
    {
        public readonly RectTransform Root;
        public readonly SkeletonGraphic Skeleton;
        public readonly Vector2 Size;
        public readonly FramingState State = new FramingState();

        readonly RawImage m_Feed;
        readonly Text m_Message;
        readonly bool m_Fill;
        Rect m_Image;

        /// <param name="fill">Crop the camera image to fill the panel. Otherwise the whole image is shown.</param>
        public CameraPanel(Transform parent, string name, float x, float y, float width, float height, bool fill)
        {
            Size = new Vector2(width, height);
            m_Fill = fill;

            var background = UiKit.Box(parent, name, UiKit.PanelDark, x, y, width, height, 0f);
            Root = background.rectTransform;
            Root.gameObject.AddComponent<RectMask2D>();

            m_Feed = UiKit.Node(Root, "Camera", 0f, 0f, width, height).gameObject.AddComponent<RawImage>();
            m_Feed.raycastTarget = false;
            m_Feed.uvRect = new Rect(1f, 0f, -1f, 1f); // shown like a mirror, which is natural for the signer
            m_Feed.enabled = false;

            Skeleton = UiKit.Node(Root, "Skeleton", 0f, 0f, width, height).gameObject.AddComponent<SkeletonGraphic>();
            m_Message = UiKit.Label(Root, "Message", "", false, 16, Color.white, 16f, height * 0.5f - 30f, width - 32f, 60f, TextAnchor.MiddleCenter);
            Layout(16f / 9f);
        }

        public void SetCamera(WebCamTexture camera, string status)
        {
            var ready = camera != null && camera.width >= 32;
            m_Feed.enabled = ready;
            m_Message.text = ready ? "" : status;
            if (!ready)
                return;

            m_Feed.texture = camera;
            Layout(camera.width / (float)camera.height);
        }

        /// <summary>Places the camera image for a camera of this aspect (width / height).</summary>
        public void Layout(float aspect)
        {
            var height = m_Fill ? Mathf.Max(Size.y, Size.x / aspect) : Mathf.Min(Size.y, Size.x / aspect);
            var width = height * aspect;
            m_Image = new Rect((Size.x - width) * 0.5f, (Size.y - height) * 0.5f, width, height);
            UiKit.Place(m_Feed.rectTransform, m_Image.x, m_Image.y, width, height);
        }

        /// <summary>Maps a tracking point (normalized camera image, unmirrored) to the panel.</summary>
        public Vector2 ToPanel(Vector3 point) =>
            new Vector2(m_Image.x + (1f - point.x) * m_Image.width, m_Image.y + point.y * m_Image.height);

        public bool InView(Vector2 point, float margin = 0f) =>
            point.x >= margin && point.x <= Size.x - margin && point.y >= margin && point.y <= Size.y - margin;
    }

    /// <summary>Smoothing and debouncing for one camera panel's skeleton and framing cards.</summary>
    public sealed class FramingState
    {
        const float LostGraceSeconds = 0.35f;

        public readonly OneEuroFilter Filter = new OneEuroFilter();
        readonly bool[] m_Ok = new bool[4];
        readonly double[] m_LastInside = new double[4];

        /// <summary>
        /// A part turns good as soon as it is clearly inside, and turns bad only after it has been outside
        /// for a moment, so single dropped frames do not flicker the cards or skeleton colors.
        /// </summary>
        public bool Debounce(int part, bool inside, bool clearlyInside, double now)
        {
            if (inside && m_Ok[part])
                m_LastInside[part] = now;
            else if (clearlyInside)
            {
                m_Ok[part] = true;
                m_LastInside[part] = now;
            }
            else if (m_Ok[part] && now - m_LastInside[part] > LostGraceSeconds)
                m_Ok[part] = false;

            return m_Ok[part];
        }
    }

    /// <summary>Thick lines and rings for the skeleton overlay. Points are in the graphic's rect, y down.</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class SkeletonGraphic : MaskableGraphic
    {
        const int RingSegments = 48;
        const int CapSegments = 10;

        readonly List<(Vector2 a, Vector2 b, Color color)> m_Lines = new List<(Vector2, Vector2, Color)>();
        readonly List<(Vector2 center, float radius, Color color)> m_Rings = new List<(Vector2, float, Color)>();

        public float Thickness = 6f;

        protected override void Awake()
        {
            base.Awake();
            raycastTarget = false;
        }

        public void Clear()
        {
            m_Lines.Clear();
            m_Rings.Clear();
            SetVerticesDirty();
        }

        public void Line(Vector2 a, Vector2 b, Color color)
        {
            m_Lines.Add((a, b, color));
            SetVerticesDirty();
        }

        public void Ring(Vector2 center, float radius, Color color)
        {
            m_Rings.Add((center, radius, color));
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var half = Thickness * 0.5f;

            foreach (var (a, b, color) in m_Lines)
            {
                var from = Local(a);
                var to = Local(b);
                var direction = to - from;
                if (direction.sqrMagnitude < 0.0001f)
                    continue;

                var side = new Vector2(-direction.y, direction.x).normalized * half;
                Quad(vh, from - side, from + side, to + side, to - side, color);
                Disc(vh, from, half, color);
                Disc(vh, to, half, color);
            }

            foreach (var (center, radius, color) in m_Rings)
            {
                var c = Local(center);
                for (var i = 0; i < RingSegments; i++)
                {
                    var a0 = i * Mathf.PI * 2f / RingSegments;
                    var a1 = (i + 1) * Mathf.PI * 2f / RingSegments;
                    var d0 = new Vector2(Mathf.Cos(a0), Mathf.Sin(a0));
                    var d1 = new Vector2(Mathf.Cos(a1), Mathf.Sin(a1));
                    Quad(vh, c + d0 * (radius - half), c + d0 * (radius + half), c + d1 * (radius + half), c + d1 * (radius - half), color);
                }
            }
        }

        static Vector2 Local(Vector2 point) => new Vector2(point.x, -point.y);

        static void Quad(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color color)
        {
            var start = vh.currentVertCount;
            Vertex(vh, a, color);
            Vertex(vh, b, color);
            Vertex(vh, c, color);
            Vertex(vh, d, color);
            vh.AddTriangle(start, start + 1, start + 2);
            vh.AddTriangle(start, start + 2, start + 3);
        }

        // Round caps so joined lines meet without notches.
        static void Disc(VertexHelper vh, Vector2 center, float radius, Color color)
        {
            var start = vh.currentVertCount;
            Vertex(vh, center, color);
            for (var i = 0; i <= CapSegments; i++)
            {
                var angle = i * Mathf.PI * 2f / CapSegments;
                Vertex(vh, center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius, color);
            }

            for (var i = 0; i < CapSegments; i++)
                vh.AddTriangle(start, start + 1 + i, start + 2 + i);
        }

        static void Vertex(VertexHelper vh, Vector2 position, Color color)
        {
            var vertex = UIVertex.simpleVert;
            vertex.position = position;
            vertex.color = color;
            vh.AddVert(vertex);
        }
    }

    /// <summary>Which body parts the camera panel can see, for the framing checks and the skeleton colors.</summary>
    public readonly struct FramingResult
    {
        public readonly bool HasPerson;
        public readonly bool Face;
        public readonly bool LeftHand;
        public readonly bool RightHand;
        public readonly bool Body;

        /// <summary>Where the signer's out-of-view hand is, for the "move in" arrow. Null when both hands show.</summary>
        public readonly Vector2? MissingHand;

        public FramingResult(bool hasPerson, bool face, bool leftHand, bool rightHand, bool body, Vector2? missingHand)
        {
            HasPerson = hasPerson;
            Face = face;
            LeftHand = leftHand;
            RightHand = rightHand;
            Body = body;
            MissingHand = missingHand;
        }

        public bool AllInFrame => Face && LeftHand && RightHand && Body;

        /// <summary>The screen title for the first thing to fix, matching the design's "Move your right hand in".</summary>
        public string Instruction =>
            !HasPerson ? "Step into the frame"
            : !Body ? "Step back a little"
            : !Face ? "Move your face in"
            : !RightHand ? "Move your right hand in"
            : !LeftHand ? "Move your left hand in"
            : "Hold still";
    }

    /// <summary>Turns tracking into framing checks and the panel's stick figure.</summary>
    public static class CopycatTracking
    {
        // BlazePose landmark indices. "Left" is the signer's left.
        const int Nose = 0;
        const int LeftShoulder = 11;
        const int RightShoulder = 12;
        const int LeftElbow = 13;
        const int RightElbow = 14;
        const int LeftWrist = 15;
        const int RightWrist = 16;
        const int LeftHip = 23;
        const int RightHip = 24;
        const int FaceNoseTip = 1;
        const float EdgeMargin = 2f;

        // The pose landmarks the figure uses, in the order of the smoothed point array.
        static readonly int[] s_PoseIndices = { Nose, LeftShoulder, RightShoulder, LeftElbow, RightElbow, LeftWrist, RightWrist, LeftHip, RightHip };
        const int NosePoint = 0, LeftShoulderPoint = 1, RightShoulderPoint = 2, LeftElbowPoint = 3, RightElbowPoint = 4;
        const int LeftWristPoint = 5, RightWristPoint = 6, LeftHipPoint = 7, RightHipPoint = 8, LeftCenter = 9, RightCenter = 10;
        const int PointCount = 11;

        // Parts shorter than this out of view do not flip a card or color, so dropped frames do not flicker.
        const float EnterMargin = 6f;     // a part must be this far inside to count as back in view

        /// <summary>Checks what the panel shows and draws a smoothed skeleton, red where a part is out of view.</summary>
        public static FramingResult Update(CameraPanel panel, TrackingResult tracking)
        {
            var skeleton = panel.Skeleton;
            var state = panel.State;
            skeleton.Clear();
            var now = Time.unscaledTimeAsDouble;
            if (tracking == null || !tracking.HasPose)
            {
                state.Filter.Reset();
                if (tracking == null)
                    return default;
                foreach (var hand in tracking.Hands)
                    skeleton.Ring(HandCenter(panel, hand), 14f, UiKit.SkeletonGreen);
                var seenFace = tracking.HasFace && panel.InView(panel.ToPanel(tracking.Face[FaceNoseTip]));
                return new FramingResult(tracking.Hands.Count > 0 || tracking.HasFace, state.Debounce(0, seenFace, seenFace, now), false, false, false, null);
            }

            AssignHands(tracking, out var leftHand, out var rightHand);
            var leftSeen = leftHand != null && HandInView(panel, leftHand, EdgeMargin);
            var rightSeen = rightHand != null && HandInView(panel, rightHand, EdgeMargin);
            var leftStrict = leftHand != null && HandInView(panel, leftHand, EnterMargin);
            var rightStrict = rightHand != null && HandInView(panel, rightHand, EnterMargin);

            // Smooth every point the figure uses, so the lines stop shaking with the model's noise.
            var raw = new Vector2[PointCount];
            for (var i = 0; i < s_PoseIndices.Length; i++)
                raw[i] = panel.ToPanel(tracking.Pose[s_PoseIndices[i]]);
            raw[LeftCenter] = leftHand != null ? HandCenter(panel, leftHand) : raw[LeftWristPoint];
            raw[RightCenter] = rightHand != null ? HandCenter(panel, rightHand) : raw[RightWristPoint];
            var p = state.Filter.Filter(raw, now);

            var bodyOk = state.Debounce(3, panel.InView(raw[LeftShoulderPoint], EdgeMargin) && panel.InView(raw[RightShoulderPoint], EdgeMargin),
                panel.InView(raw[LeftShoulderPoint], EnterMargin) && panel.InView(raw[RightShoulderPoint], EnterMargin), now);
            var faceOk = state.Debounce(0, panel.InView(raw[NosePoint], EdgeMargin), panel.InView(raw[NosePoint], EnterMargin), now);
            var leftOk = state.Debounce(1, leftSeen, leftStrict, now);
            var rightOk = state.Debounce(2, rightSeen, rightStrict, now);

            var shoulderWidth = Mathf.Max(30f, Vector2.Distance(p[LeftShoulderPoint], p[RightShoulderPoint]));
            var headRadius = 0.32f * shoulderWidth;
            var handRadius = Mathf.Max(8f, 0.12f * shoulderWidth);
            Color Tint(bool ok) => ok ? UiKit.SkeletonGreen : UiKit.SkeletonRed;

            // Head, neck and torso, shaped like the design's figure.
            skeleton.Ring(p[NosePoint], headRadius, Tint(faceOk));
            var neck = (p[LeftShoulderPoint] + p[RightShoulderPoint]) * 0.5f;
            skeleton.Line(new Vector2(p[NosePoint].x, p[NosePoint].y + headRadius), neck, Tint(bodyOk));
            skeleton.Line(p[LeftShoulderPoint], p[RightShoulderPoint], Tint(bodyOk));
            skeleton.Line(p[RightShoulderPoint], p[RightHipPoint], Tint(bodyOk));
            skeleton.Line(p[RightHipPoint], p[LeftHipPoint], Tint(bodyOk));
            skeleton.Line(p[LeftHipPoint], p[LeftShoulderPoint], Tint(bodyOk));
            DrawArm(skeleton, p[LeftShoulderPoint], p[LeftElbowPoint], p[LeftWristPoint], p[LeftCenter], handRadius, Tint(leftOk));
            DrawArm(skeleton, p[RightShoulderPoint], p[RightElbowPoint], p[RightWristPoint], p[RightCenter], handRadius, Tint(rightOk));

            Vector2? missing = !rightOk ? p[RightCenter] : !leftOk ? p[LeftCenter] : (Vector2?)null;
            return new FramingResult(true, faceOk, leftOk, rightOk, bodyOk, missing);
        }

        static void DrawArm(SkeletonGraphic skeleton, Vector2 shoulder, Vector2 elbow, Vector2 wrist, Vector2 hand, float radius, Color color)
        {
            skeleton.Line(shoulder, elbow, color);
            skeleton.Line(elbow, wrist, color);
            skeleton.Ring(hand, radius, color);
        }

        static Vector2 HandCenter(CameraPanel panel, TrackedHand hand)
        {
            var sum = Vector2.zero;
            foreach (var point in hand.Landmarks)
                sum += panel.ToPanel(point);
            return sum / hand.Landmarks.Length;
        }

        static bool HandInView(CameraPanel panel, TrackedHand hand, float margin)
        {
            foreach (var point in hand.Landmarks)
            {
                if (!panel.InView(panel.ToPanel(point), margin))
                    return false;
            }

            return true;
        }

        // Each hand belongs to the nearer pose wrist. Without a pose, the signer's left is on the image's right.
        static void AssignHands(TrackingResult tracking, out TrackedHand left, out TrackedHand right)
        {
            left = null;
            right = null;
            foreach (var hand in tracking.Hands)
            {
                var wrist = (Vector2)hand.Landmarks[0];
                var isLeft = tracking.HasPose
                    ? Vector2.Distance(wrist, tracking.Pose[LeftWrist]) < Vector2.Distance(wrist, tracking.Pose[RightWrist])
                    : wrist.x > 0.5f;

                if (isLeft && left == null)
                    left = hand;
                else if (!isLeft && right == null)
                    right = hand;
                else if (left == null)
                    left = hand;
                else
                    right ??= hand;
            }
        }
    }
}
