using System;
using UnityEngine;
using UnityEngine.UI;

namespace Asl
{
    /// <summary>The copycat onboarding screens, in order. Each matches a frame in the Figma "copycat" section.</summary>
    public enum CopycatStep
    {
        Welcome,         // "first"
        DeviceSetup,     // "device setup"
        BodyFraming,     // "body framing": live checks for face, hands and body
        FramingDone,     // "body framing" with the large check
        Tutorial,        // "gameplay tutorial": the instruction clip plays
        TutorialPrompt,  // "indicator to click icon": arrow points at the signing button
        Signing,         // "camera opens": sign MONKEY
        SignRecognized,  // "user signs, clicks button to end": arrow points at the button to stop
        StarToIris,      // star moves from the monkey to Iris
        Success,         // "successful sign"
    }

    /// <summary>
    /// Builds every element of the copycat screens once, on a uGUI canvas sized to the 393 x 852 design frame,
    /// and shows the ones each step needs. The flow logic lives in <see cref="CopycatFlow"/>.
    /// </summary>
    public sealed class CopycatView
    {
        const float CenterX = 196.5f;
        const float DotSize = 12f;
        const float ActiveDotWidth = 20f;
        const float DotGap = 6f;
        const float StarSize = 60f;
        const float CheckSize = 144f;
        static readonly Vector2 s_StarOnMonkey = new Vector2(293f, 416f);
        static readonly Vector2 s_StarWithIris = new Vector2(140f, 645f);
        static readonly Vector2 s_HintArrow = new Vector2(60f, 749f);

        public event Action NextClicked;
        public event Action SignClicked;
        public event Action SkipClicked;
        public event Action TutorialFinished;

        public readonly CameraPanel FramingCamera;
        public readonly CameraPanel SigningCamera;

        readonly GameObject m_Canvas;
        readonly Image[] m_Dots = new Image[4];
        readonly Text m_Title;
        readonly VideoPanel m_Welcome;
        readonly VideoPanel m_StandUp;
        readonly VideoPanel m_PhoneSetup;
        readonly VideoPanel m_Iris;
        readonly VideoPanel m_MonkeyExample;
        readonly FramingCard[] m_Cards = new FramingCard[4];
        readonly RectTransform m_MoveInArrow;
        readonly RawImage m_Cat;
        readonly RawImage m_CatShadow;
        readonly RawImage m_Monkey;
        readonly RawImage m_MonkeyShadow;
        readonly RawImage m_Star;
        readonly RawImage m_SignButton;
        readonly RawImage m_HintArrow;
        readonly RawImage m_NextButton;
        readonly Image m_SkipButton;
        readonly RawImage m_Check;

        /// <param name="captureCamera">Renders the canvas through this camera instead of as a screen overlay.</param>
        public CopycatView(Camera captureCamera = null)
        {
            m_Canvas = new GameObject("Copycat UI") { layer = LayerMask.NameToLayer("UI") };
            var canvas = m_Canvas.AddComponent<Canvas>();
            if (captureCamera != null)
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = captureCamera;
            }
            else
            {
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            }

            // Fit the whole phone frame on screen at any window size; the cream background fills the rest.
            var scaler = m_Canvas.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(UiKit.PhoneWidth, UiKit.PhoneHeight);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            m_Canvas.AddComponent<GraphicRaycaster>();

            var background = UiKit.Box(m_Canvas.transform, "Background", UiKit.Cream, 0f, 0f, 0f, 0f, 0f).rectTransform;
            background.anchorMin = Vector2.zero;
            background.anchorMax = Vector2.one;
            background.offsetMin = background.offsetMax = Vector2.zero;

            var phone = UiKit.Node(m_Canvas.transform, "Phone", 0f, 0f, UiKit.PhoneWidth, UiKit.PhoneHeight);
            phone.anchorMin = phone.anchorMax = phone.pivot = new Vector2(0.5f, 0.5f);
            phone.anchoredPosition = Vector2.zero;

            // Progress dots and title.
            for (var i = 0; i < m_Dots.Length; i++)
                m_Dots[i] = UiKit.Box(phone, $"Dot {i + 1}", UiKit.DotGrey, 0f, 63f, DotSize, DotSize, DotSize * 0.5f);
            m_Title = UiKit.Label(phone, "Title", "", false, 24, UiKit.TitleBrown, 0f, 101f, UiKit.PhoneWidth, 80f, TextAnchor.UpperCenter);
            m_Title.lineSpacing = 0.85f;

            // Instruction clips. The design shows the monkey clip cropped to its middle.
            var whole = new Rect(0f, 0f, 1f, 1f);
            m_Welcome = new VideoPanel(phone, "welcome", 34f, 173f, 325f, 325f, false, whole, new Vector2(232f, 430.5f));
            m_StandUp = new VideoPanel(phone, "phone_stand_up", 76.5f, 176f, 240f, 240f, false, whole, new Vector2(190f, 355f));
            m_PhoneSetup = new VideoPanel(phone, "phone_setup", 25f, 448f, 343f, 238f, true, whole, null);
            m_Iris = new VideoPanel(phone, "help_iris", 76.5f, 159f, 240f, 240f, false, whole, new Vector2(196f, 341f));
            m_Iris.Finished += () => TutorialFinished?.Invoke();

            // Camera panels. The tall framing panel shows the whole camera image so the checks match what the
            // signer sees; the wide signing panel is close enough to the camera's shape to crop.
            FramingCamera = new CameraPanel(phone, "Framing camera", 34f, 173f, 332f, 493f, fill: false);
            m_MoveInArrow = UiKit.Picture(FramingCamera.Root, "Move in arrow", "arrow_move_in", 0f, 0f, 45.67f, 37f).rectTransform;
            m_MoveInArrow.pivot = new Vector2(0.5f, 0.5f);
            SigningCamera = new CameraPanel(phone, "Signing camera", 34f, 152f, 326f, 247f, fill: true);
            m_MonkeyExample = new VideoPanel(phone, "monkey_sign", 46f, 165f, 59.675f, 84f, true, new Rect(0.1479f, 0f, 0.7104f, 1f), null);

            // Iris the cat (flipped to face right, as in the design), the monkey and the star.
            m_CatShadow = UiKit.Picture(phone, "Iris shadow", "shadow_cat", 42f, 688f, 110f, 16f);
            m_Cat = UiKit.Picture(phone, "Iris", "iris_cat", 0f, 576f, 168f, 137f);
            m_Cat.uvRect = new Rect(1f, 0f, -1f, 1f);
            m_MonkeyShadow = UiKit.Picture(phone, "Monkey shadow", "shadow_monkey", 213f, 558f, 140f, 18f);
            m_Monkey = UiKit.Picture(phone, "Monkey", "monkey", 199f, 416f, 168f, 168f);
            m_Star = UiKit.Picture(phone, "Star", "star", s_StarOnMonkey.x, s_StarOnMonkey.y, StarSize, StarSize);

            m_SignButton = UiKit.Picture(phone, "Sign button", "button_sign", CenterX - 50f, 717f, 100f, 100f);
            m_SignButton.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            UiKit.Move(m_SignButton.rectTransform, CenterX, 767f);
            UiKit.MakeButton(m_SignButton, () => SignClicked?.Invoke());
            m_HintArrow = UiKit.Picture(phone, "Hint arrow", "arrow_hint", s_HintArrow.x, s_HintArrow.y, 61.33f, 36f);

            // The export includes the button's drop shadow, so it is a little larger than the 343 x 68 button.
            m_NextButton = UiKit.Picture(phone, "Next button", "button_next", 21f, 730f, 351f, 76f);
            UiKit.MakeButton(m_NextButton, () => NextClicked?.Invoke());

            // Offered after repeated misses, so a signer the model can't read is never stuck.
            m_SkipButton = UiKit.Box(phone, "Skip button", UiKit.Hex(0xFFB800), 278f, 742f, 88f, 50f, 25f);
            UiKit.Label(m_SkipButton.transform, "Label", "Skip", false, 18, Color.black, 0f, 0f, 88f, 50f, TextAnchor.MiddleCenter);
            UiKit.MakeButton(m_SkipButton, () => SkipClicked?.Invoke());
            m_SkipButton.gameObject.SetActive(false);

            string[] icons = { "icon_face", "icon_hand_left", "icon_hand_right", "icon_body" };
            for (var i = 0; i < m_Cards.Length; i++)
                m_Cards[i] = new FramingCard(phone, icons[i], 31f + i * 86f, 703f);

            m_Check = UiKit.Picture(phone, "Check", "check_large", 0f, 0f, CheckSize, CheckSize);
            m_Check.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        }

        public void SetVisible(bool visible) => m_Canvas.SetActive(visible);

        /// <summary>Shows the elements for a step, in their starting state.</summary>
        public void Apply(CopycatStep step)
        {
            var game = step >= CopycatStep.Tutorial;
            var framing = step == CopycatStep.BodyFraming || step == CopycatStep.FramingDone;
            var signing = step >= CopycatStep.Signing;

            SetDots(step switch
            {
                CopycatStep.Welcome => 0,
                CopycatStep.DeviceSetup => 1,
                CopycatStep.BodyFraming or CopycatStep.FramingDone => 2,
                CopycatStep.Success => -1,
                _ => 3,
            });

            switch (step)
            {
                case CopycatStep.Welcome:
                    SetTitle("Welcome to CopyCat!", 101f, 287f);
                    break;
                case CopycatStep.DeviceSetup:
                    SetTitle("Set up the phone upright an arm’s length away", 101f, 312f);
                    break;
                case CopycatStep.BodyFraming:
                    SetTitle("Step into the frame");
                    break;
                case CopycatStep.Tutorial:
                case CopycatStep.TutorialPrompt:
                    SetTitle("Help Iris get the star");
                    break;
                case CopycatStep.Signing:
                case CopycatStep.SignRecognized:
                    SetTitle("Sign “MONKEY”");
                    break;
                default:
                    SetTitle("");
                    break;
            }

            m_Welcome.SetVisible(step == CopycatStep.Welcome);
            m_StandUp.SetVisible(step == CopycatStep.DeviceSetup);
            m_PhoneSetup.SetVisible(step == CopycatStep.DeviceSetup);
            m_Iris.SetVisible(step == CopycatStep.Tutorial || step == CopycatStep.TutorialPrompt);
            m_MonkeyExample.SetVisible(step == CopycatStep.Signing || step == CopycatStep.SignRecognized);

            FramingCamera.Root.gameObject.SetActive(framing);
            SigningCamera.Root.gameObject.SetActive(signing);
            m_MoveInArrow.gameObject.SetActive(false);
            foreach (var card in m_Cards)
                card.SetVisible(framing);
            if (step == CopycatStep.FramingDone)
                SetFraming(new FramingResult(true, true, true, true, true, null));

            // Iris sits a little lower once the game starts.
            var irisY = step == CopycatStep.Welcome ? 556f : 576f;
            UiKit.Move(m_Cat.rectTransform, step == CopycatStep.Welcome ? 7f : 0f, irisY);
            UiKit.Move(m_CatShadow.rectTransform, step == CopycatStep.Welcome ? 49f : 42f, irisY + 112f);
            m_Cat.gameObject.SetActive(step == CopycatStep.Welcome || game);
            m_CatShadow.gameObject.SetActive(step == CopycatStep.Welcome || game);
            m_Monkey.gameObject.SetActive(game);
            m_MonkeyShadow.gameObject.SetActive(game);
            m_Star.gameObject.SetActive(game);
            SetStarProgress(step == CopycatStep.Success ? 1f : 0f);

            m_SignButton.gameObject.SetActive(game && step != CopycatStep.Success);
            m_SignButton.rectTransform.localScale = Vector3.one;
            m_HintArrow.gameObject.SetActive(step == CopycatStep.TutorialPrompt || step == CopycatStep.SignRecognized);
            UiKit.Move(m_HintArrow.rectTransform, s_HintArrow.x, s_HintArrow.y);
            m_SkipButton.gameObject.SetActive(false);
            m_NextButton.gameObject.SetActive(step == CopycatStep.Welcome || step == CopycatStep.DeviceSetup || step == CopycatStep.Success);

            m_Check.gameObject.SetActive(step == CopycatStep.FramingDone || step == CopycatStep.Success);
            UiKit.Move(m_Check.rectTransform, CenterX, (step == CopycatStep.Success ? 426f : 354f) + CheckSize * 0.5f);
            SetCheckProgress(1f);
        }

        /// <summary>Single-line titles sit at 106 in the design; longer ones start at 101 and wrap.</summary>
        public void SetTitle(string text, float top = 106f, float width = UiKit.PhoneWidth)
        {
            m_Title.text = text;
            UiKit.Place(m_Title.rectTransform, CenterX - width * 0.5f, top, width, 80f);
        }

        public void SetFraming(FramingResult result)
        {
            m_Cards[0].Set(result.Face);
            m_Cards[1].Set(result.LeftHand);
            m_Cards[2].Set(result.RightHand);
            m_Cards[3].Set(result.Body);

            // A white arrow inside the panel points the out-of-view hand back in.
            var missing = result.HasPerson && result.Face && result.Body ? result.MissingHand : null;
            m_MoveInArrow.gameObject.SetActive(missing != null);
            if (missing == null)
                return;

            var size = FramingCamera.Size;
            var fromRight = missing.Value.x > size.x * 0.5f;
            var y = Mathf.Clamp(missing.Value.y, 40f, size.y - 40f);
            UiKit.Move(m_MoveInArrow, fromRight ? size.x - 50f : 50f, y);
            m_MoveInArrow.localScale = new Vector3(fromRight ? 1f : -1f, 1f, 1f); // the image points left
        }

        /// <summary>Animations that run every frame: the pulsing hint arrow and the signing button while recording.</summary>
        public void Tick(float time, bool recording)
        {
            if (m_HintArrow.gameObject.activeSelf)
                UiKit.Move(m_HintArrow.rectTransform, s_HintArrow.x + 8f * Mathf.Sin(time * Mathf.PI * 2.4f), s_HintArrow.y);

            var pulse = recording ? 1f + 0.05f * Mathf.Sin(time * Mathf.PI * 3f) : 1f;
            m_SignButton.rectTransform.localScale = new Vector3(pulse, pulse, 1f);
        }

        public void SetSkipVisible(bool visible) => m_SkipButton.gameObject.SetActive(visible);

        /// <summary>Moves the star from the monkey to Iris along a small arc. 0 is on the monkey, 1 beside Iris.</summary>
        public void SetStarProgress(float progress)
        {
            var t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(progress));
            var position = Vector2.Lerp(s_StarOnMonkey, s_StarWithIris, t) + Vector2.down * (70f * Mathf.Sin(Mathf.PI * t));
            UiKit.Move(m_Star.rectTransform, position.x, position.y);
            var scale = 1f + 0.25f * Mathf.Sin(Mathf.PI * t);
            m_Star.rectTransform.localScale = new Vector3(scale, scale, 1f);
        }

        /// <summary>Pops the large check in. 0 is hidden, 1 is full size.</summary>
        public void SetCheckProgress(float progress)
        {
            var t = Mathf.Clamp01(progress);
            var scale = t < 1f ? Mathf.Sin(t * Mathf.PI * 0.75f) / Mathf.Sin(Mathf.PI * 0.75f) : 1f; // slight overshoot
            m_Check.rectTransform.localScale = new Vector3(scale, scale, 1f);
        }

        // The active step's dot is wider. index -1 shows every dot complete.
        void SetDots(int index)
        {
            var total = (m_Dots.Length - 1) * DotGap;
            for (var i = 0; i < m_Dots.Length; i++)
                total += i == index ? ActiveDotWidth : DotSize;

            var x = CenterX + 0.5f - total * 0.5f;
            for (var i = 0; i < m_Dots.Length; i++)
            {
                var width = i == index ? ActiveDotWidth : DotSize;
                m_Dots[i].color = index < 0 || i <= index ? UiKit.DotBlue : UiKit.DotGrey;
                UiKit.Place(m_Dots[i].rectTransform, x, 63f, width, DotSize);
                x += width + DotGap;
            }
        }

        public void Dispose()
        {
            m_Welcome.Dispose();
            m_StandUp.Dispose();
            m_PhoneSetup.Dispose();
            m_Iris.Dispose();
            m_MonkeyExample.Dispose();
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(m_Canvas);
            else
                UnityEngine.Object.DestroyImmediate(m_Canvas);
        }

        /// <summary>One of the four framing status cards: face, left hand, right hand, body.</summary>
        sealed class FramingCard
        {
            const float Width = 74f;
            const float Height = 98f;
            const float Border = 3f;
            const float Radius = 16f;

            readonly Image m_Border;
            readonly Image m_Fill;
            readonly RawImage m_Status;
            readonly Texture m_Check;
            readonly Texture m_Cross;

            public FramingCard(Transform parent, string icon, float x, float y)
            {
                m_Border = UiKit.Box(parent, $"{icon} card", UiKit.CardGreen, x, y, Width, Height, Radius);
                m_Fill = UiKit.Box(m_Border.transform, "Fill", Color.white, Border, Border, Width - 2f * Border, Height - 2f * Border, Radius - Border);
                UiKit.Picture(m_Border.transform, "Icon", icon, 19f, 15f, 36f, 36f);
                m_Status = UiKit.Picture(m_Border.transform, "Status", "check_small", 25f, 59f, 24f, 24f);
                m_Check = m_Status.texture;
                m_Cross = UiKit.LoadTexture("cross_small");
            }

            public void SetVisible(bool visible) => m_Border.gameObject.SetActive(visible);

            public void Set(bool ok)
            {
                m_Border.color = ok ? UiKit.CardGreen : UiKit.CardRed;
                m_Fill.color = ok ? Color.white : UiKit.CardRedFill;
                m_Status.texture = ok ? m_Check : m_Cross;
            }
        }
    }
}
