using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;

namespace Asl
{
    /// <summary>
    /// Runs the copycat onboarding from the Figma design: welcome, device setup, live body framing, then the
    /// tutorial game where the signer signs MONKEY to give Iris the star. It ends on the success screen,
    /// whose button starts the onboarding again.
    /// Keys: N skips to the next step, F1 toggles the developer recognition view.
    /// </summary>
    [RequireComponent(typeof(AslRecognizer), typeof(AslDebugView))]
    public sealed class CopycatFlow : MonoBehaviour
    {
        const string TargetSign = "monkey";
        const float FramingHoldSeconds = 0.75f;   // everything in frame this long before moving on
        const float FramingDoneSeconds = 1.5f;
        const float StarSeconds = 0.9f;
        const float CheckDelaySeconds = 0.3f;
        const float CheckPopSeconds = 0.35f;
        const float MessageSeconds = 2f;
        const int MissesBeforeSkip = 2;

        AslRecognizer m_Recognizer;
        AslDebugView m_DebugView;
        CopycatView m_View;
        CopycatStep m_Step;
        float m_StepStart;
        float m_FramedSince = -1f;
        float m_MessageUntil = -1f;
        int m_Misses;
        bool m_DebugMode;

        void Awake()
        {
            m_Recognizer = GetComponent<AslRecognizer>();
            m_DebugView = GetComponent<AslDebugView>();
            m_DebugView.enabled = false;

            EnsureEventSystem();
            m_View = new CopycatView();
            m_View.NextClicked += OnNext;
            m_View.SignClicked += OnSign;
            m_View.TutorialFinished += OnTutorialFinished;
            m_View.SkipClicked += OnSkip;
            m_Recognizer.SignClassified += OnSignClassified;
        }

        void Start() => Show(CopycatStep.Welcome);

        void OnDestroy()
        {
            if (m_Recognizer != null)
                m_Recognizer.SignClassified -= OnSignClassified;
            m_View?.Dispose();
        }

        void Show(CopycatStep step)
        {
            m_Step = step;
            m_StepStart = Time.unscaledTime;
            m_FramedSince = -1f;
            m_MessageUntil = -1f;
            if (step == CopycatStep.Signing)
                m_Misses = 0;

            // Open the camera a screen early so it is running by the framing step.
            if (step >= CopycatStep.DeviceSetup)
                m_Recognizer.BeginCamera();
            if (step == CopycatStep.Signing)
                m_Recognizer.SetMode(AslMode.Words);
            m_Recognizer.SetRecognitionActive(step == CopycatStep.Signing);

            m_View.Apply(step);
            if (step == CopycatStep.Success)
                m_View.SetCheckProgress(0f);
        }

        void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.f1Key.wasPressedThisFrame)
                SetDebugMode(!m_DebugMode);
            if (m_DebugMode)
                return;
            if (keyboard != null && keyboard.nKey.wasPressedThisFrame)
            {
                Show(m_Step == CopycatStep.Success ? CopycatStep.Welcome : m_Step + 1);
                return;
            }

            var now = Time.unscaledTime;
            var elapsed = now - m_StepStart;
            m_View.Tick(now, m_Step == CopycatStep.Signing && m_Recognizer.IsRecording);

            switch (m_Step)
            {
                case CopycatStep.BodyFraming:
                    UpdateFraming(now);
                    break;
                case CopycatStep.FramingDone:
                    UpdateCamera(m_View.FramingCamera);
                    if (elapsed >= FramingDoneSeconds)
                        Show(CopycatStep.Tutorial);
                    break;
                case CopycatStep.Signing:
                case CopycatStep.SignRecognized:
                    UpdateCamera(m_View.SigningCamera);
                    if (m_MessageUntil >= 0f && now >= m_MessageUntil)
                    {
                        m_MessageUntil = -1f;
                        m_View.SetTitle("Sign “MONKEY”");
                    }
                    break;
                case CopycatStep.StarToIris:
                    UpdateCamera(m_View.SigningCamera);
                    m_View.SetStarProgress(elapsed / StarSeconds);
                    if (elapsed >= StarSeconds + CheckDelaySeconds)
                        Show(CopycatStep.Success);
                    break;
                case CopycatStep.Success:
                    UpdateCamera(m_View.SigningCamera);
                    m_View.SetCheckProgress(elapsed / CheckPopSeconds);
                    break;
            }
        }

        void UpdateFraming(float now)
        {
            var result = UpdateCamera(m_View.FramingCamera);
            m_View.SetFraming(result);
            m_View.SetTitle(result.Instruction);

            if (!result.AllInFrame)
                m_FramedSince = -1f;
            else if (m_FramedSince < 0f)
                m_FramedSince = now;
            else if (now - m_FramedSince >= FramingHoldSeconds)
                Show(CopycatStep.FramingDone);
        }

        FramingResult UpdateCamera(CameraPanel panel)
        {
            panel.SetCamera(m_Recognizer.Camera, m_Recognizer.Camera == null ? m_Recognizer.Status : "Starting camera…");
            return CopycatTracking.Update(panel, m_Recognizer.Camera != null ? m_Recognizer.LastTracking : null);
        }

        void OnNext()
        {
            switch (m_Step)
            {
                case CopycatStep.Welcome:
                    Show(CopycatStep.DeviceSetup);
                    break;
                case CopycatStep.DeviceSetup:
                    Show(CopycatStep.BodyFraming);
                    break;
                case CopycatStep.Success:
                    // The design ends the flow here. Starting over keeps the demo ready for the next person.
                    Show(CopycatStep.Welcome);
                    break;
            }
        }

        void OnTutorialFinished()
        {
            if (m_Step == CopycatStep.Tutorial)
                Show(CopycatStep.TutorialPrompt);
        }

        // The signing button starts signing, then stops it.
        void OnSign()
        {
            switch (m_Step)
            {
                case CopycatStep.Tutorial:
                case CopycatStep.TutorialPrompt:
                    Show(CopycatStep.Signing);
                    break;
                case CopycatStep.Signing:
                    // Stopping mid-sign classifies what was signed so far, which may recognize it now.
                    if (m_Recognizer.IsRecording)
                        m_Recognizer.FinishSign();
                    if (m_Step == CopycatStep.SignRecognized)
                        Show(CopycatStep.StarToIris);
                    else if (m_MessageUntil < 0f)
                        ShowMessage("Sign “MONKEY” first");
                    break;
                case CopycatStep.SignRecognized:
                    Show(CopycatStep.StarToIris);
                    break;
            }
        }

        void OnSignClassified(SignScore[] scores)
        {
            if (m_Step != CopycatStep.Signing)
                return;

            Debug.Log($"Copycat sign guesses: {string.Join(", ", System.Array.ConvertAll(scores, score => $"{score.Label} {score.Score:P1}"))}");
            if (IsTarget(scores))
            {
                Show(CopycatStep.SignRecognized);
                return;
            }

            m_Misses++;
            if (m_Misses >= MissesBeforeSkip)
            {
                m_View.SetSkipVisible(true);
                ShowMessage("Not quite. You can skip ahead");
            }
            else
            {
                ShowMessage("Not quite, try again");
            }
        }

        // Moves on as if the sign was made, so the demo never stalls on a sign the model can't read.
        void OnSkip()
        {
            if (m_Step == CopycatStep.Signing)
                Show(CopycatStep.StarToIris);
        }

        // The signs model is unsure between similar signs, so MONKEY counts if it is a confident top-three guess.
        static bool IsTarget(SignScore[] scores)
        {
            foreach (var score in scores)
            {
                if (score.Label == TargetSign && score.Score >= AslRecognizer.AcceptThreshold)
                    return true;
            }

            return false;
        }

        void ShowMessage(string message)
        {
            m_View.SetTitle(message);
            m_MessageUntil = Time.unscaledTime + MessageSeconds;
        }

        void SetDebugMode(bool on)
        {
            m_DebugMode = on;
            m_DebugView.enabled = on;
            m_View.SetVisible(!on);
            if (on)
            {
                m_Recognizer.BeginCamera();
                m_Recognizer.SetRecognitionActive(true);
            }
            else
            {
                Show(m_Step);
            }
        }

        static void EnsureEventSystem()
        {
            if (FindAnyObjectByType<EventSystem>() != null)
                return;

            var events = new GameObject("EventSystem", typeof(EventSystem));
            events.AddComponent<InputSystemUIInputModule>().AssignDefaultActions();
        }
    }
}
