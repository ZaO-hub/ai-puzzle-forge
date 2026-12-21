using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace PuzzleForge.Night
{
    /// <summary>
    /// Toggle switches in order. Submitting happens automatically once the
    /// configured length is reached; a wrong answer is reset by OnRejected.
    /// </summary>
    public class SwitchSequencePanel : MechanismPanel
    {
        private readonly List<string> _selected = new List<string>();
        private SwitchModel[] _switches;
        private Text _sequenceText;
        private int _requiredLength;

        protected override string InstructionText
        {
            get { return "按正确顺序依次扳动开关；顺序错误会自动复位。"; }
        }

        protected override bool UsesConfirmButton { get { return false; } }

        protected override void BuildControls()
        {
            var p = Mechanism == null ? null : Mechanism.@params;
            _switches = p == null || p.switches == null ? new SwitchModel[0] : p.switches;
            _requiredLength = p == null ? 0 : p.length;
            if (_requiredLength <= 0)
            {
                _requiredLength = _switches.Length;
            }

            const float spacing = 170f;
            var startX = -(_switches.Length - 1) * spacing * 0.5f;
            for (var i = 0; i < _switches.Length; i++)
            {
                var sw = _switches[i];
                if (sw == null)
                {
                    continue;
                }
                var switchId = sw.id;
                var label = string.IsNullOrEmpty(sw.label) ? sw.id : sw.label;
                SceneUi.MakeButton(Frame, "Switch_" + (string.IsNullOrEmpty(switchId) ? i.ToString() : switchId),
                    label, new Vector2(0.5f, 0.5f),
                    new Vector2(startX + i * spacing, 50f), new Vector2(128f, 128f),
                    new Color(0.25f, 0.20f, 0.18f), 46, () => Toggle(switchId));
            }

            var sequenceRt = SceneUi.Centered("Sequence", Frame, new Vector2(0f, -60f), new Vector2(760f, 46f));
            _sequenceText = SceneUi.Label(sequenceRt, "", 26, SceneUi.ColText, TextAnchor.MiddleCenter);
            RefreshSequence();
        }

        private void Toggle(string switchId)
        {
            if (string.IsNullOrEmpty(switchId) || _selected.Count >= _requiredLength)
            {
                return;
            }

            _selected.Add(switchId);
            RefreshSequence();

            if (_selected.Count >= _requiredLength)
            {
                Submit();
            }
        }

        private void RefreshSequence()
        {
            if (_sequenceText == null)
            {
                return;
            }
            if (_selected.Count == 0)
            {
                _sequenceText.text = "当前顺序：—";
                return;
            }

            var labels = new List<string>();
            for (var i = 0; i < _selected.Count; i++)
            {
                var sw = FindSwitch(_selected[i]);
                labels.Add(sw == null || string.IsNullOrEmpty(sw.label) ? _selected[i] : sw.label);
            }
            _sequenceText.text = "当前顺序：" + string.Join(" → ", labels.ToArray());
        }

        private SwitchModel FindSwitch(string id)
        {
            if (_switches == null)
            {
                return null;
            }
            for (var i = 0; i < _switches.Length; i++)
            {
                if (_switches[i] != null && _switches[i].id == id)
                {
                    return _switches[i];
                }
            }
            return null;
        }

        public override string[] CollectAnswer()
        {
            return _selected.ToArray();
        }

        public override void OnRejected()
        {
            _selected.Clear();
            RefreshSequence();
        }
    }
}
