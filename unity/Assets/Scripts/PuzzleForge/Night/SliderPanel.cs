using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace PuzzleForge.Night
{
    /// <summary>Snap-to-step slider with minus/plus buttons and confirm.</summary>
    public class SliderPanel : MechanismPanel
    {
        private const float SliderWidth = 620f;

        private Slider _slider;
        private RectTransform _fill;
        private RectTransform _knob;
        private Text _valueText;
        private float _value;
        private float _min;
        private float _max;
        private float _step;
        private bool _updating;
        private string _label;

        protected override string InstructionText
        {
            get { return "拖动滑杆或点击加减，调到目标值后确认。"; }
        }

        protected override void BuildControls()
        {
            var p = Mechanism == null ? null : Mechanism.@params;
            _min = p == null ? 0f : p.min;
            _max = p == null ? 10f : p.max;
            _step = p == null ? 1f : p.step;
            if (!(_step > 0f))
            {
                _step = 1f;
            }
            if (!(_max > _min))
            {
                _max = _min + _step;
            }
            _label = p == null || string.IsNullOrEmpty(p.label) ? "刻度" : p.label;
            _value = Snap(_min);

            var sliderRt = SceneUi.Centered("Slider", Frame, new Vector2(0f, 55f), new Vector2(SliderWidth, 36f));
            var background = SceneUi.AddImage(sliderRt, new Color(0.10f, 0.14f, 0.18f), null, true);

            _fill = SceneUi.NewRect("Fill", sliderRt);
            _fill.anchorMin = new Vector2(0f, 0f);
            _fill.anchorMax = new Vector2(0f, 1f);
            _fill.offsetMin = Vector2.zero;
            _fill.offsetMax = Vector2.zero;
            SceneUi.AddImage(_fill, new Color(0.22f, 0.48f, 0.38f));

            _knob = SceneUi.NewRect("Knob", sliderRt);
            _knob.anchorMin = new Vector2(0f, 0.5f);
            _knob.anchorMax = new Vector2(0f, 0.5f);
            _knob.pivot = new Vector2(0.5f, 0.5f);
            _knob.sizeDelta = new Vector2(38f, 38f);
            SceneUi.AddImage(_knob, new Color(0.92f, 0.80f, 0.52f), UiSprites.Circle);

            _slider = sliderRt.gameObject.AddComponent<Slider>();
            _slider.fillRect = null;
            _slider.handleRect = null;
            _slider.targetGraphic = background;
            _slider.transition = Selectable.Transition.None;
            _slider.direction = Slider.Direction.LeftToRight;
            _slider.wholeNumbers = false;
            _slider.minValue = _min;
            _slider.maxValue = _max;
            _slider.SetValueWithoutNotify(_value);
            _slider.onValueChanged.AddListener(OnSliderChanged);

            SceneUi.MakeButton(Frame, "MinusButton", "−", new Vector2(0.5f, 0.5f),
                new Vector2(-355f, 55f), new Vector2(64f, 64f), new Color(0.22f, 0.26f, 0.32f), 42,
                () => Adjust(-_step));
            SceneUi.MakeButton(Frame, "PlusButton", "+", new Vector2(0.5f, 0.5f),
                new Vector2(355f, 55f), new Vector2(64f, 64f), new Color(0.22f, 0.26f, 0.32f), 42,
                () => Adjust(_step));

            var valueRt = SceneUi.Centered("Value", Frame, new Vector2(0f, -25f), new Vector2(760f, 50f));
            _valueText = SceneUi.Label(valueRt, "", 30, SceneUi.ColText, TextAnchor.MiddleCenter);

            RefreshVisual();
        }

        private float Snap(float value)
        {
            var steps = Mathf.Round((value - _min) / _step);
            return Mathf.Clamp(_min + steps * _step, _min, _max);
        }

        private void OnSliderChanged(float value)
        {
            if (_updating)
            {
                return;
            }
            _value = Snap(value);
            _updating = true;
            if (_slider != null)
            {
                _slider.SetValueWithoutNotify(_value);
            }
            _updating = false;
            RefreshVisual();
        }

        private void Adjust(float delta)
        {
            _value = Snap(_value + delta);
            _updating = true;
            if (_slider != null)
            {
                _slider.SetValueWithoutNotify(_value);
            }
            _updating = false;
            RefreshVisual();
        }

        private void RefreshVisual()
        {
            var normalized = Mathf.InverseLerp(_min, _max, _value);
            if (_fill != null)
            {
                _fill.anchorMax = new Vector2(normalized, 1f);
            }
            if (_knob != null)
            {
                _knob.anchoredPosition = new Vector2(normalized * SliderWidth, 0f);
            }
            if (_valueText != null)
            {
                _valueText.text = _label + "：" + FormatValue(_value) +
                                  (Mechanism != null && Mechanism.@params != null ? Mechanism.@params.unit : "");
            }
        }

        private string FormatValue(float value)
        {
            var whole = Mathf.Abs(_step - Mathf.Round(_step)) < 0.0001f &&
                        Mathf.Abs(_min - Mathf.Round(_min)) < 0.0001f &&
                        Mathf.Abs(_max - Mathf.Round(_max)) < 0.0001f;
            if (whole)
            {
                return Mathf.RoundToInt(value).ToString(CultureInfo.InvariantCulture);
            }
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        public override string[] CollectAnswer()
        {
            return new[] { _value.ToString("0.###", CultureInfo.InvariantCulture) };
        }
    }
}
