using System.Collections.Generic;
using UnityEngine;

namespace Asl
{
    /// <summary>Developer view (F1 in the copycat flow): camera, skeleton, recognized word and history.</summary>
    [RequireComponent(typeof(AslRecognizer))]
    public sealed class AslDebugView : MonoBehaviour
    {
        const int MaxHistory = 8;

        AslRecognizer m_Recognizer;
        readonly List<string> m_History = new List<string>();
        string m_Word = "";
        GUIStyle m_WordStyle;
        GUIStyle m_TextStyle;

        void Awake()
        {
            m_Recognizer = GetComponent<AslRecognizer>();
            m_Recognizer.ResultRecognized += OnResult;
        }

        void OnDestroy()
        {
            m_Recognizer.ResultRecognized -= OnResult;
        }

        void OnResult(AslResult result)
        {
            if (result.Kind == AslResultKind.Letter)
                return; // Letters appear in the spelled text instead.

            m_Word = result.Label;
            m_History.Insert(0, $"{result.Label} ({result.Confidence:P0})");
            if (m_History.Count > MaxHistory)
                m_History.RemoveAt(m_History.Count - 1);
        }

        void OnGUI()
        {
            m_WordStyle ??= new GUIStyle(GUI.skin.label) { fontSize = 72, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white } };
            m_TextStyle ??= new GUIStyle(GUI.skin.label) { fontSize = 18, normal = { textColor = Color.white } };

            GUI.color = Color.black;
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = Color.white;

            var camera = m_Recognizer.Camera;
            var view = new Rect(0, 0, Screen.width, Screen.height);
            if (camera != null && camera.width >= 32)
            {
                view = FitRect(camera.width / (float)camera.height);
                // The picture always displays like a mirror, because that is natural for the signer.
                GUI.DrawTextureWithTexCoords(view, camera, new Rect(1, 0, -1, 1));
                DrawTracking(view);
            }

            DrawPanels();
        }

        Rect FitRect(float aspect)
        {
            var width = Screen.width;
            var height = width / aspect;
            if (height > Screen.height)
            {
                height = Screen.height;
                width = Mathf.RoundToInt(height * aspect);
            }

            return new Rect((Screen.width - width) * 0.5f, (Screen.height - height) * 0.5f, width, height);
        }

        void DrawTracking(Rect view)
        {
            var tracking = m_Recognizer.LastTracking;
            if (tracking == null)
                return;

            if (tracking.HasPose)
            {
                GUI.color = new Color(0.2f, 0.8f, 1f);
                for (var i = 0; i < tracking.Pose.Length; i++)
                    DrawPoint(view, tracking.Pose[i], 6f);
            }

            if (tracking.HasFace)
            {
                GUI.color = new Color(1f, 0.85f, 0.2f);
                // Every fourth point is enough to show the mesh is on the face.
                for (var i = 0; i < tracking.Face.Length; i += 4)
                    DrawPoint(view, tracking.Face[i], 3f);
            }

            GUI.color = new Color(0.3f, 1f, 0.4f);
            foreach (var hand in tracking.Hands)
            {
                foreach (var point in hand.Landmarks)
                    DrawPoint(view, point, 8f);
            }

            GUI.color = Color.white;
        }

        static void DrawPoint(Rect view, Vector3 point, float size)
        {
            var x = view.x + (1f - point.x) * view.width;
            var y = view.y + point.y * view.height;
            GUI.DrawTexture(new Rect(x - size * 0.5f, y - size * 0.5f, size, size), Texture2D.whiteTexture);
        }

        void DrawPanels()
        {
            GUI.color = new Color(0f, 0f, 0f, 0.65f);
            var wordRect = new Rect(0, Screen.height - 130, Screen.width, 130);
            GUI.DrawTexture(wordRect, Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(0, 0, 420, 330), Texture2D.whiteTexture);
            GUI.color = Color.white;

            var letters = m_Recognizer.Mode == AslMode.Letters;
            var spelled = m_Recognizer.SpelledText;
            var word = letters
                ? (spelled.Length > 0 ? spelled : "Hold a letter still")
                : m_Recognizer.IsRecording ? "Signing..." : (m_Word.Length > 0 ? m_Word : "Raise your hands and sign");
            GUI.Label(wordRect, word, m_WordStyle);

            GUILayout.BeginArea(new Rect(12, 8, 400, 320));
            GUILayout.Label(m_Recognizer.Status, m_TextStyle);
            GUILayout.Label($"Mode: {m_Recognizer.Mode} (L to switch)", m_TextStyle);

            if (letters)
            {
                GUILayout.Label($"Tracking: {m_Recognizer.TrackingFps:0} fps", m_TextStyle);
                var current = m_Recognizer.CurrentLetter;
                GUILayout.Label(current == null
                    ? "Letter: no hand"
                    : $"Letter: {char.ToUpperInvariant(current.Value)} {m_Recognizer.CurrentLetterConfidence:P0}  hold {m_Recognizer.LetterProgress:P0}{(m_Recognizer.HandMoving ? "  (moving)" : "")}", m_TextStyle);
                if (current != null)
                    GUILayout.Label($"Top guesses: {m_Recognizer.TopLetterGuesses}", m_TextStyle);
                GUILayout.Label("Space: space   Backspace: delete", m_TextStyle);
                GUILayout.Label("R: repeat letter   X: clear", m_TextStyle);
                GUILayout.Label("C: next camera", m_TextStyle);
                GUILayout.EndArea();
                return;
            }

            GUILayout.Label($"Tracking: {m_Recognizer.TrackingFps:0} fps   Mirror input: {(m_Recognizer.Mirror ? "on" : "off")}", m_TextStyle);
            var faceSource = m_Recognizer.LastTracking == null ? "-" : m_Recognizer.LastTracking.HasFace ? "mesh" : m_Recognizer.LastTracking.HasPose ? "estimated from pose" : "none";
            GUILayout.Label($"Face: {faceSource}", m_TextStyle);
            GUILayout.Label("Drop hands to finish a sign. Space: finish now", m_TextStyle);
            GUILayout.Label("M: mirror input   C: next camera", m_TextStyle);

            var scores = m_Recognizer.LastScores;
            if (scores != null)
            {
                GUILayout.Label(m_Recognizer.LastClipAccepted ? "Last sign:" : "Last sign (below threshold):", m_TextStyle);
                foreach (var score in scores)
                    GUILayout.Label($"  {score.Label}: {score.Score:P0}", m_TextStyle);
            }

            if (m_History.Count > 0)
                GUILayout.Label("History: " + string.Join(", ", m_History), m_TextStyle);
            GUILayout.EndArea();
        }
    }

    /// <summary>Adds the recognizer to whatever scene plays, so pressing Play is the only setup step.</summary>
    static class AslBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            var demo = new GameObject("ASL Demo");
            demo.AddComponent<AslRecognizer>();
            demo.AddComponent<AslDebugView>();
            demo.AddComponent<CopycatFlow>();    // starts at the copycat Welcome screen
        }
    }
}
