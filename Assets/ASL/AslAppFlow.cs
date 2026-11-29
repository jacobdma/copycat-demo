using UnityEngine;
using UnityEngine.InputSystem;

namespace Asl
{
    public enum AppScreen
    {
        Welcome,
        RestPhone,
        FrameCorrectly,
        FrameYourself,
        Game,
        Recognition,
    }

    /// <summary>The order of the onboarding screens, ending at live recognition.</summary>
    public static class AppScreenOrder
    {
        public static AppScreen Next(AppScreen screen) => screen == AppScreen.Recognition ? screen : screen + 1;

        public static AppScreen Back(AppScreen screen) => screen == AppScreen.Welcome ? screen : screen - 1;
    }

    /// <summary>
    /// Shows the Figma screens as exported images, with invisible buttons over the drawn ones.
    /// Positions are fractions of the phone frame, measured from the exports.
    /// </summary>
    [RequireComponent(typeof(AslRecognizer), typeof(AslDebugView))]
    public sealed class AslAppFlow : MonoBehaviour
    {
        const float PhoneAspect = 393f / 852f;

        // Left, top, right and bottom as fractions of the phone frame.
        static readonly Vector4 s_LargeButton = new Vector4(0.064f, 0.857f, 0.936f, 0.937f);
        static readonly Vector4 s_TopBack = new Vector4(0.04f, 0.05f, 0.14f, 0.10f);
        static readonly Vector4 s_TopNext = new Vector4(0.78f, 0.05f, 0.94f, 0.10f);
        static readonly Vector4 s_PageBack = new Vector4(0.066f, 0.754f, 0.188f, 0.810f);
        static readonly Vector4 s_PageNext = new Vector4(0.812f, 0.754f, 0.934f, 0.810f);
        static readonly Vector4 s_IconArea = new Vector4(0f, 0.26f, 1f, 0.735f);
        static readonly Vector4 s_StatusBar = new Vector4(0f, 0f, 1f, 0.05f);
        static readonly Color s_CardColor = new Color32(255, 240, 204, 255);
        const float CardMargin = 0.028f;
        const float CardSidePadding = 0.04f;

        AslRecognizer m_Recognizer;
        AslDebugView m_View;
        AppScreen m_Screen = AppScreen.Welcome;
        Texture2D[] m_Screens;
        GUIStyle m_MessageStyle;

        public static string ResourceName(AppScreen screen)
        {
            switch (screen)
            {
                case AppScreen.Welcome: return "ASL/UI/screen_welcome";
                case AppScreen.Game: return "ASL/UI/screen_game";
                case AppScreen.RestPhone: return "ASL/UI/screen_rest_phone";
                case AppScreen.FrameCorrectly: return "ASL/UI/screen_frame_correctly";
                case AppScreen.FrameYourself: return "ASL/UI/screen_frame_yourself";
                default: return null;
            }
        }

        void Awake()
        {
            m_Recognizer = GetComponent<AslRecognizer>();
            m_View = GetComponent<AslDebugView>();
            m_View.enabled = false;

            m_Screens = new Texture2D[(int)AppScreen.Recognition];
            for (var i = 0; i < m_Screens.Length; i++)
            {
                m_Screens[i] = Resources.Load<Texture2D>(ResourceName((AppScreen)i));
                if (m_Screens[i] == null)
                    Debug.LogError($"Missing screen image: {ResourceName((AppScreen)i)}");
            }
        }

        void Update()
        {
            // Escape leaves recognition, because that screen has no drawn back button yet.
            var keyboard = Keyboard.current;
            if (m_Screen == AppScreen.Recognition && keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
                Show(AppScreenOrder.Back(m_Screen));
        }

        void Show(AppScreen screen)
        {
            m_Screen = screen;
            m_View.enabled = screen == AppScreen.Recognition;
            m_Recognizer.SetRecognitionActive(screen == AppScreen.Recognition);
            if (screen == AppScreen.FrameYourself || screen == AppScreen.Recognition)
                m_Recognizer.BeginCamera();
        }

        void OnGUI()
        {
            if (m_Screen == AppScreen.Recognition)
                return;

            var phone = PhoneRect();
            DrawColor(new Rect(0, 0, Screen.width, Screen.height), Color.white);

            var image = m_Screens[(int)m_Screen];
            if (image != null)
                GUI.DrawTexture(phone, image);

            // The exports include a phone status bar, which does not belong in the app.
            DrawColor(Place(phone, s_StatusBar), Color.white);

            if (m_Screen == AppScreen.FrameYourself)
                DrawCameraCard(phone);

            DrawButtons(phone);
        }

        static Rect PhoneRect()
        {
            var height = (float)Screen.height;
            var width = height * PhoneAspect;
            if (width > Screen.width)
            {
                width = Screen.width;
                height = width / PhoneAspect;
            }

            return new Rect((Screen.width - width) * 0.5f, (Screen.height - height) * 0.5f, width, height);
        }

        static Rect Place(Rect phone, Vector4 area)
        {
            return new Rect(
                phone.x + area.x * phone.width,
                phone.y + area.y * phone.height,
                (area.z - area.x) * phone.width,
                (area.w - area.y) * phone.height);
        }

        void DrawButtons(Rect phone)
        {
            switch (m_Screen)
            {
                case AppScreen.Welcome:
                    NextButton(phone, s_LargeButton);
                    break;
                case AppScreen.Game:
                    NextButton(phone, s_LargeButton);
                    NextButton(phone, s_TopNext);
                    BackButton(phone, s_TopBack);
                    break;
                default:
                    NextButton(phone, s_PageNext);
                    NextButton(phone, s_TopNext);
                    BackButton(phone, s_PageBack);
                    BackButton(phone, s_TopBack);
                    break;
            }
        }

        void NextButton(Rect phone, Vector4 area)
        {
            if (GUI.Button(Place(phone, area), GUIContent.none, GUIStyle.none))
                Show(AppScreenOrder.Next(m_Screen));
        }

        void BackButton(Rect phone, Vector4 area)
        {
            if (GUI.Button(Place(phone, area), GUIContent.none, GUIStyle.none))
                Show(AppScreenOrder.Back(m_Screen));
        }

        // Covers the camera icon and shows the whole camera view in a card shaped like the camera.
        void DrawCameraCard(Rect phone)
        {
            var area = Place(phone, s_IconArea);
            DrawColor(area, Color.white);

            var camera = m_Recognizer.Camera;
            var ready = camera != null && camera.width >= 32;
            var aspect = ready ? camera.width / (float)camera.height : 16f / 9f;

            var margin = CardMargin * phone.width;
            var width = area.width - 2f * (CardSidePadding * phone.width);
            var height = (width - 2f * margin) / aspect + 2f * margin;
            if (height > area.height)
            {
                height = area.height;
                width = (height - 2f * margin) * aspect + 2f * margin;
            }

            var card = new Rect(area.center.x - width * 0.5f, area.center.y - height * 0.5f, width, height);
            GUI.DrawTexture(card, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, s_CardColor, 0f, 2f * margin);

            var inner = new Rect(card.x + margin, card.y + margin, card.width - 2f * margin, card.height - 2f * margin);
            DrawColor(inner, Color.black);

            if (!ready)
            {
                m_MessageStyle ??= new GUIStyle(GUI.skin.label) { fontSize = 16, wordWrap = true, alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white } };
                GUI.Label(inner, camera == null ? m_Recognizer.Status : "Starting camera...", m_MessageStyle);
                return;
            }

            // The full image, displayed like a mirror.
            GUI.DrawTextureWithTexCoords(inner, camera, new Rect(1f, 0f, -1f, 1f));
            DrawTracking(inner);
        }

        void DrawTracking(Rect area)
        {
            var tracking = m_Recognizer.LastTracking;
            if (tracking == null)
                return;

            if (tracking.HasPose)
            {
                GUI.color = new Color(0.2f, 0.8f, 1f);
                foreach (var point in tracking.Pose)
                    DrawPoint(area, point, 5f);
            }

            GUI.color = new Color(0.3f, 1f, 0.4f);
            foreach (var hand in tracking.Hands)
            {
                foreach (var point in hand.Landmarks)
                    DrawPoint(area, point, 5f);
            }

            GUI.color = Color.white;
        }

        static void DrawPoint(Rect area, Vector3 point, float size)
        {
            if (point.x < 0f || point.x > 1f || point.y < 0f || point.y > 1f)
                return;

            GUI.DrawTexture(new Rect(area.x + (1f - point.x) * area.width - size * 0.5f, area.y + point.y * area.height - size * 0.5f, size, size), Texture2D.whiteTexture);
        }

        static void DrawColor(Rect rect, Color color)
        {
            var previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
