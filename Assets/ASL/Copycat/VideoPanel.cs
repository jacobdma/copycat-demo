using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

namespace Asl
{
    /// <summary>
    /// One of the design's animated instructions (GIFs in Figma, MP4 clips here), with the optional
    /// "0.5x" speed and replay buttons. The clip's first frame shows until playback starts.
    /// </summary>
    public sealed class VideoPanel
    {
        const float ControlSize = 48f;
        const float ControlGap = 16f;

        public event Action Finished;

        readonly GameObject m_Group;
        readonly RawImage m_Image;
        readonly VideoPlayer m_Player;
        readonly RenderTexture m_Target;
        readonly Text m_SpeedLabel;
        bool m_Visible;

        /// <param name="clip">Name under Resources/ASL/UI/Video, with a matching "_poster" image.</param>
        /// <param name="uv">The part of the clip shown, for clips the design crops.</param>
        /// <param name="controls">Top-left of the speed and replay buttons, or null for none.</param>
        public VideoPanel(Transform parent, string clip, float x, float y, float width, float height, bool loop, Rect uv, Vector2? controls)
        {
            m_Group = UiKit.Node(parent, clip, 0f, 0f, UiKit.PhoneWidth, UiKit.PhoneHeight).gameObject;
            m_Group.SetActive(false);

            m_Image = UiKit.Picture(m_Group.transform, "Video", $"Video/{clip}_poster", x, y, width, height);
            m_Image.uvRect = uv;

            var videoClip = UiKit.Load<VideoClip>($"Video/{clip}");
            m_Player = m_Image.gameObject.AddComponent<VideoPlayer>();
            m_Player.playOnAwake = false;
            m_Player.isLooping = loop;
            m_Player.waitForFirstFrame = true;
            m_Player.skipOnDrop = true;
            m_Player.audioOutputMode = VideoAudioOutputMode.None;
            m_Player.renderMode = VideoRenderMode.RenderTexture;
            m_Player.clip = videoClip;
            if (videoClip != null)
            {
                m_Target = new RenderTexture((int)videoClip.width, (int)videoClip.height, 0) { name = clip };
                m_Player.targetTexture = m_Target;
            }

            m_Player.started += _ => m_Image.texture = m_Target;
            m_Player.loopPointReached += _ =>
            {
                if (!loop)
                    Finished?.Invoke();
            };

            if (controls == null)
                return;

            var position = controls.Value;
            var speed = UiKit.Box(m_Group.transform, "Speed", Color.white, position.x, position.y, ControlSize, ControlSize, ControlSize * 0.5f);
            m_SpeedLabel = UiKit.Label(speed.transform, "Label", "0.5x", true, 14, UiKit.SpeedText, 0f, 0f, ControlSize, ControlSize, TextAnchor.MiddleCenter);
            UiKit.MakeButton(speed, ToggleSpeed);

            var replay = UiKit.Picture(m_Group.transform, "Replay", "button_replay", position.x + ControlSize + ControlGap, position.y, ControlSize, ControlSize);
            UiKit.MakeButton(replay, Replay);
        }

        /// <summary>Shows the panel and plays from the start, or hides and stops it.</summary>
        public void SetVisible(bool visible)
        {
            if (visible == m_Visible)
                return;

            m_Visible = visible;
            m_Group.SetActive(visible);
            if (visible)
                Replay();
            else
                m_Player.Stop();
        }

        public void Replay()
        {
            if (!Application.isPlaying || m_Player.clip == null)
                return;

            if (m_Player.isPrepared)
                m_Player.time = 0;
            m_Player.Play();
        }

        void ToggleSpeed()
        {
            var slow = m_Player.playbackSpeed > 0.75f;
            m_Player.playbackSpeed = slow ? 0.5f : 1f;
            m_SpeedLabel.text = slow ? "1x" : "0.5x";
        }

        public void Dispose()
        {
            if (m_Target == null)
                return;

            m_Target.Release();
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(m_Target);
            else
                UnityEngine.Object.DestroyImmediate(m_Target);
        }
    }
}
