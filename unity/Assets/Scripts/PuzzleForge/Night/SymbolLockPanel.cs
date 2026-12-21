using UnityEngine;
using UnityEngine.UI;

namespace PuzzleForge.Night
{
    /// <summary>Click each slot to cycle its symbol; confirm to submit.</summary>
    public class SymbolLockPanel : MechanismPanel
    {
        private int _slotCount;
        private string[] _symbols;
        private int[] _values;
        private Text[] _slotLabels;

        protected override string InstructionText
        {
            get { return "点击每个符号可以循环切换，确认后提交。"; }
        }

        protected override void BuildControls()
        {
            var p = Mechanism == null ? null : Mechanism.@params;
            _symbols = p == null ? null : p.symbols;
            if (_symbols == null || _symbols.Length == 0)
            {
                _symbols = new[] { "○", "△", "□", "◇" };
            }

            _slotCount = p == null ? 1 : p.slots;
            if (_slotCount <= 0)
            {
                _slotCount = Mechanism != null && Mechanism.answer != null ? Mechanism.answer.Length : 1;
            }
            if (_slotCount <= 0)
            {
                _slotCount = 1;
            }

            _values = new int[_slotCount];
            _slotLabels = new Text[_slotCount];
            const float spacing = 170f;
            var startX = -(_slotCount - 1) * spacing * 0.5f;

            for (var i = 0; i < _slotCount; i++)
            {
                var index = i;
                var button = SceneUi.MakeButton(Frame, "LockSlot" + i, _symbols[0],
                    new Vector2(0.5f, 0.5f),
                    new Vector2(startX + i * spacing, 45f),
                    new Vector2(130f, 130f),
                    new Color(0.14f, 0.19f, 0.26f), 60, () => Cycle(index));
                _slotLabels[i] = button.GetComponentInChildren<Text>();
            }

            RefreshSlots();
        }

        private void Cycle(int index)
        {
            if (_values == null || index < 0 || index >= _values.Length)
            {
                return;
            }
            _values[index] = (_values[index] + 1) % _symbols.Length;
            RefreshSlots();
        }

        private void RefreshSlots()
        {
            if (_slotLabels == null)
            {
                return;
            }
            for (var i = 0; i < _slotLabels.Length; i++)
            {
                if (_slotLabels[i] != null)
                {
                    _slotLabels[i].text = _symbols[_values[i] % _symbols.Length];
                }
            }
        }

        public override string[] CollectAnswer()
        {
            var result = new string[_slotCount];
            for (var i = 0; i < _slotCount; i++)
            {
                result[i] = _symbols[(_values == null || i >= _values.Length ? 0 : _values[i]) % _symbols.Length];
            }
            return result;
        }
    }
}
