using System;
using UnityEngine;
using UnityEngine.UI;

namespace PuzzleForge.Night
{
    /// <summary>
    /// Base class for the mechanism panels. The panel owns only the local input
    /// widgets; confirmation, answer comparison and rewards go through the
    /// SceneRuntime via the onSubmit callback.
    /// </summary>
    public abstract class MechanismPanel : MonoBehaviour
    {
        protected Mechanism Mechanism;
        protected string DisplayName;
        protected RectTransform Frame;
        protected Text FeedbackText;
        protected Button ConfirmButton;

        private Action<string[]> _onSubmit;
        private Action _onCancel;

        protected abstract string InstructionText { get; }
        protected virtual bool UsesConfirmButton { get { return true; } }

        public string MechanismId
        {
            get { return Mechanism == null ? null : Mechanism.id; }
        }

        public void Initialize(Mechanism mechanism, string displayName, Action<string[]> onSubmit, Action onCancel)
        {
            Mechanism = mechanism;
            DisplayName = displayName;
            _onSubmit = onSubmit;
            _onCancel = onCancel;

            SceneUi.Stretch((RectTransform)transform);
            BuildBase(UsesConfirmButton);
            BuildControls();
        }

        protected abstract void BuildControls();
        public abstract string[] CollectAnswer();

        /// <summary>Called after a wrong submission. Sequence panels reset their input.</summary>
        public virtual void OnRejected()
        {
        }

        public void ShowFeedback(string message, bool correct)
        {
            if (FeedbackText == null)
            {
                return;
            }
            FeedbackText.text = message ?? "";
            FeedbackText.color = correct
                ? new Color(0.56f, 0.88f, 0.62f)
                : new Color(1f, 0.68f, 0.58f);
        }

        public void ClearFeedback()
        {
            if (FeedbackText != null)
            {
                FeedbackText.text = "";
            }
        }

        protected void Submit()
        {
            var callback = _onSubmit;
            if (callback != null)
            {
                callback(CollectAnswer());
            }
        }

        protected void Cancel()
        {
            var callback = _onCancel;
            if (callback != null)
            {
                callback();
            }
        }

        private void BuildBase(bool showConfirm)
        {
            Frame = SceneUi.Centered("Frame", transform, Vector2.zero, new Vector2(900f, 620f));
            var background = Frame.gameObject.AddComponent<Image>();
            background.color = SceneUi.ColPanel;
            background.raycastTarget = true;

            SceneUi.Shape(Frame, "BorderTop", new Vector2(0f, 300f), new Vector2(900f, 4f),
                new Color(0.20f, 0.31f, 0.42f));

            var titleRt = SceneUi.Centered("Title", Frame, new Vector2(0f, 250f), new Vector2(800f, 64f));
            SceneUi.Label(titleRt, BuildTitle(), 40, SceneUi.ColText, TextAnchor.MiddleCenter);

            var clueText = BuildClueText();
            var hasClue = !string.IsNullOrEmpty(clueText);
            var hintRt = SceneUi.Centered("Instruction", Frame,
                new Vector2(0f, hasClue ? 162f : 195f),
                new Vector2(800f, hasClue ? 80f : 40f));
            SceneUi.Label(hintRt,
                hasClue ? InstructionText + "\n" + clueText : InstructionText,
                hasClue ? 18 : 22, SceneUi.ColDim, TextAnchor.MiddleCenter);

            var feedbackRt = SceneUi.Centered("Feedback", Frame, new Vector2(0f, -140f), new Vector2(800f, 46f));
            FeedbackText = SceneUi.Label(feedbackRt, "", 25, new Color(1f, 0.68f, 0.58f),
                TextAnchor.MiddleCenter);

            if (showConfirm)
            {
                ConfirmButton = SceneUi.MakeButton(Frame, "ConfirmButton", "确认",
                    new Vector2(0.5f, 0.5f), new Vector2(-140f, -245f), new Vector2(230f, 70f),
                    new Color(0.16f, 0.42f, 0.24f), 30, Submit);
                SceneUi.MakeButton(Frame, "CancelButton", "取消",
                    new Vector2(0.5f, 0.5f), new Vector2(140f, -245f), new Vector2(230f, 70f),
                    new Color(0.30f, 0.32f, 0.40f), 30, Cancel);
            }
            else
            {
                SceneUi.MakeButton(Frame, "CancelButton", "取消",
                    new Vector2(0.5f, 0.5f), new Vector2(0f, -245f), new Vector2(230f, 70f),
                    new Color(0.30f, 0.32f, 0.40f), 30, Cancel);
            }
        }

        private string BuildClueText()
        {
            if (Mechanism == null || Mechanism.clue == null || Mechanism.clue.Length == 0)
            {
                return "";
            }
            var lines = new System.Collections.Generic.List<string>();
            for (var i = 0; i < Mechanism.clue.Length; i++)
            {
                var line = Mechanism.clue[i];
                if (!string.IsNullOrEmpty(line))
                {
                    lines.Add(line);
                }
            }
            return string.Join("\n", lines.ToArray());
        }

        private string BuildTitle()
        {
            var type = Mechanism == null ? "" : TypeDisplayName(Mechanism.type);
            if (string.IsNullOrEmpty(DisplayName))
            {
                return type;
            }
            if (string.IsNullOrEmpty(type))
            {
                return DisplayName;
            }
            return DisplayName + " · " + type;
        }

        private static string TypeDisplayName(string type)
        {
            switch (type)
            {
                case "symbol_lock": return "符号锁";
                case "switch_sequence": return "开关序列";
                case "slider": return "刻度盘";
                case "mirror_light": return "镜阵";
                default: return "机关";
            }
        }
    }

    public static class MechanismPanelFactory
    {
        public static MechanismPanel Create(Mechanism mechanism, Transform parent, string displayName,
            Action<string[]> onSubmit, Action onCancel)
        {
            if (mechanism == null)
            {
                return null;
            }

            var go = new GameObject("MechanismPanel_" + mechanism.type, typeof(RectTransform));
            go.transform.SetParent(parent, false);

            MechanismPanel panel;
            switch (mechanism.type)
            {
                case "symbol_lock":
                    panel = go.AddComponent<SymbolLockPanel>();
                    break;
                case "switch_sequence":
                    panel = go.AddComponent<SwitchSequencePanel>();
                    break;
                case "slider":
                    panel = go.AddComponent<SliderPanel>();
                    break;
                case "mirror_light":
                    panel = go.AddComponent<MirrorLightPanel>();
                    break;
                default:
                    panel = go.AddComponent<UnsupportedMechanismPanel>();
                    break;
            }
            panel.Initialize(mechanism, displayName, onSubmit, onCancel);
            return panel;
        }
    }

    /// <summary>Safety net for scripts that bypass the validator with an unknown type.</summary>
    public class UnsupportedMechanismPanel : MechanismPanel
    {
        protected override string InstructionText { get { return "当前客户端不支持这种机关类型。"; } }
        protected override bool UsesConfirmButton { get { return false; } }
        protected override void BuildControls() { }
        public override string[] CollectAnswer() { return new string[0]; }
    }
}
