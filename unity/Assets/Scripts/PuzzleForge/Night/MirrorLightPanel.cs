using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace PuzzleForge.Night
{
    /// <summary>
    /// 2D light-routing mechanism. The player rotates mirrors between "/" and "\";
    /// the beam preview updates immediately and the final state is submitted with
    /// the confirm button.
    /// </summary>
    public class MirrorLightPanel : MechanismPanel
    {
        private static readonly Color CellColor = new Color(0.07f, 0.09f, 0.13f, 1f);
        private static readonly Color CellBorderColor = new Color(0.12f, 0.16f, 0.22f, 1f);
        private static readonly Color BeamCellColor = new Color(0.58f, 0.41f, 0.16f, 1f);
        private static readonly Color BeamColor = new Color(1f, 0.76f, 0.34f, 1f);
        private static readonly Color MirrorTextColor = new Color(0.93f, 0.90f, 0.84f, 1f);
        private static readonly Color MirrorShadowColor = new Color(0f, 0f, 0f, 0.55f);
        private static readonly Color ErrorBeamColor = new Color(1f, 0.34f, 0.26f, 1f);

        private int _cols;
        private int _rows;
        private float _cellSize;
        private float _beamThickness;
        private float _beamHalf;
        private float _mirrorLineLength;
        private float _mirrorLineThickness;
        private bool _beamHit;
        private float _errorFlashUntil;
        private MechanismParams _params;

        private readonly List<Image> _cellImages = new List<Image>();
        private readonly List<Text> _beamTexts = new List<Text>();
        private readonly List<Image> _beamInImages = new List<Image>();
        private readonly List<Image> _beamOutImages = new List<Image>();
        private readonly List<RectTransform> _mirrorLines = new List<RectTransform>();
        private readonly List<RectTransform> _mirrorShadows = new List<RectTransform>();
        private readonly List<float> _mirrorAngles = new List<float>();
        private readonly List<float> _mirrorTargetAngles = new List<float>();
        private readonly List<int> _mirrorByCell = new List<int>();
        private readonly List<MirrorBeamStep> _path = new List<MirrorBeamStep>();
        private string[] _orientations = new string[0];
        private Image _targetGlow;
        private Text _targetMarker;

        protected override string InstructionText
        {
            get { return "转动镜片，让光束折到目标镜片，再确认。"; }
        }

        protected override void BuildControls()
        {
            _params = Mechanism == null ? null : Mechanism.@params;
            _cols = _params == null ? 0 : _params.cols;
            _rows = _params == null ? 0 : _params.rows;
            if (_cols <= 0)
            {
                _cols = 5;
            }
            if (_rows <= 0)
            {
                _rows = 5;
            }

            var mirrors = _params == null || _params.mirrors == null
                ? new MirrorCell[0]
                : _params.mirrors;
            _orientations = new string[mirrors.Length];
            for (var i = 0; i < _orientations.Length; i++)
            {
                _orientations[i] = "/";
            }

            _cellSize = Mathf.Min(64f, Mathf.Min(252f / _cols, 252f / _rows));
            if (_cellSize < 20f)
            {
                _cellSize = 20f;
            }
            _beamThickness = Mathf.Clamp(_cellSize * 0.11f, 3.5f, 7f);
            _beamHalf = (_cellSize - 3f) * 0.5f;
            _mirrorLineLength = Mathf.Max(18f, _cellSize * 0.62f);
            _mirrorLineThickness = Mathf.Max(4f, _cellSize * 0.10f);
            _beamHit = false;
            _errorFlashUntil = 0f;

            var gridRt = SceneUi.Centered("MirrorGrid", Frame, new Vector2(0f, 42f),
                new Vector2(_cols * _cellSize, _rows * _cellSize));
            SceneUi.AddImage(gridRt, CellBorderColor);

            var cellCount = _cols * _rows;
            _cellImages.Clear();
            _beamTexts.Clear();
            _beamInImages.Clear();
            _beamOutImages.Clear();
            _mirrorByCell.Clear();
            _mirrorByCell.Capacity = cellCount;
            _mirrorLines.Clear();
            _mirrorShadows.Clear();
            _mirrorAngles.Clear();
            _mirrorTargetAngles.Clear();
            _targetGlow = null;
            _targetMarker = null;
            for (var i = 0; i < cellCount; i++)
            {
                _mirrorByCell.Add(-1);
            }

            for (var r = 0; r < _rows; r++)
            {
                for (var c = 0; c < _cols; c++)
                {
                    var index = (r * _cols) + c;
                    var cell = SceneUi.Anchored("Cell_" + r + "_" + c, gridRt,
                        new Vector2(0f, 1f), new Vector2(0f, 1f),
                        new Vector2(c * _cellSize, -r * _cellSize),
                        new Vector2(_cellSize - 3f, _cellSize - 3f));
                    var image = SceneUi.AddImage(cell, CellColor);
                    _cellImages.Add(image);

                    // Thin segments are children of the cell, added before the
                    // labels so they sit above the tile background but below the
                    // mirror/source glyphs.
                    _beamInImages.Add(CreateBeamImage(cell, "BeamIn"));
                    _beamOutImages.Add(CreateBeamImage(cell, "BeamOut"));

                    var beamRt = SceneUi.Anchored("Beam", cell,
                        new Vector2(0f, 1f), new Vector2(0f, 1f),
                        new Vector2(3f, -2f), new Vector2(18f, 18f));
                    _beamTexts.Add(SceneUi.Label(beamRt, "", 16, SceneUi.ColLamp,
                        TextAnchor.UpperLeft));

                    if (IsStart(r, c))
                    {
                        var startLabel = SceneUi.Anchored("StartMarker", cell,
                            new Vector2(1f, 1f), new Vector2(1f, 1f),
                            new Vector2(-3f, -2f), new Vector2(_cellSize - 6f, 16f));
                        SceneUi.Label(startLabel,
                            "灯" + MirrorLightSolver.ArrowGlyph(StartDirection()),
                            14, new Color(1f, 0.90f, 0.62f), TextAnchor.UpperRight);
                    }
                    if (IsTarget(r, c))
                    {
                        var glowRt = SceneUi.Centered("TargetGlow", cell,
                            Vector2.zero, new Vector2(_cellSize * 1.65f, _cellSize * 1.65f));
                        var glow = SceneUi.AddImage(glowRt,
                            new Color(1f, 0.76f, 0.32f, 0f), UiSprites.Glow);
                        glow.raycastTarget = false;
                        glowRt.SetAsFirstSibling();
                        _targetGlow = glow;

                        var targetMarker = SceneUi.Centered("TargetMarker", cell,
                            new Vector2(0f, -_cellSize * 0.32f), new Vector2(_cellSize - 6f, 18f));
                        _targetMarker = SceneUi.Label(targetMarker, "◎", 16, SceneUi.ColLamp,
                            TextAnchor.MiddleCenter);
                    }
                }
            }

            for (var i = 0; i < mirrors.Length; i++)
            {
                var mirror = mirrors[i];
                if (mirror == null || mirror.row < 0 || mirror.row >= _rows ||
                    mirror.col < 0 || mirror.col >= _cols)
                {
                    _mirrorLines.Add(null);
                    _mirrorShadows.Add(null);
                    _mirrorAngles.Add(0f);
                    _mirrorTargetAngles.Add(0f);
                    continue;
                }
                var index = (mirror.row * _cols) + mirror.col;
                _mirrorByCell[index] = i;
                _cellImages[index].raycastTarget = true;
                var cell = _cellImages[index].transform;
                var button = _cellImages[index].gameObject.AddComponent<Button>();
                button.targetGraphic = _cellImages[index];
                button.transition = Selectable.Transition.None;
                var mirrorIndex = i;
                button.onClick.AddListener(() => Rotate(mirrorIndex));

                var angle = OrientationAngle(_orientations[i]);
                var shadow = SceneUi.Shape(cell, "MirrorShadow",
                    new Vector2(2f, -2f),
                    new Vector2(_mirrorLineLength + 1f, _mirrorLineThickness + 3f),
                    MirrorShadowColor, null, angle);
                var line = SceneUi.Shape(cell, "MirrorLine", Vector2.zero,
                    new Vector2(_mirrorLineLength, _mirrorLineThickness),
                    MirrorTextColor, null, angle);
                _mirrorShadows.Add(shadow.rectTransform);
                _mirrorLines.Add(line.rectTransform);
                _mirrorAngles.Add(angle);
                _mirrorTargetAngles.Add(angle);
            }

            RefreshLight();
        }

        private Image CreateBeamImage(Transform cell, string name)
        {
            var image = SceneUi.Shape(cell, name, Vector2.zero,
                new Vector2(1f, _beamThickness), BeamColor);
            image.raycastTarget = false;
            image.gameObject.SetActive(false);
            return image;
        }

        private static float OrientationAngle(string orientation)
        {
            return orientation == "/" ? 45f : -45f;
        }

        private static Vector2 DirectionVector(string direction)
        {
            switch (direction)
            {
                case "E": return new Vector2(1f, 0f);
                case "S": return new Vector2(0f, -1f);
                case "W": return new Vector2(-1f, 0f);
                case "N": return new Vector2(0f, 1f);
                default: return Vector2.zero;
            }
        }

        private void Update()
        {
            var step = 720f * Time.unscaledDeltaTime;
            for (var i = 0; i < _mirrorLines.Count; i++)
            {
                var line = _mirrorLines[i];
                if (line == null)
                {
                    continue;
                }
                _mirrorAngles[i] = Mathf.MoveTowardsAngle(
                    _mirrorAngles[i], _mirrorTargetAngles[i], step);
                var rotation = new Vector3(0f, 0f, _mirrorAngles[i]);
                line.localEulerAngles = rotation;
                if (i < _mirrorShadows.Count && _mirrorShadows[i] != null)
                {
                    _mirrorShadows[i].localEulerAngles = rotation;
                }
            }

            if (_targetGlow != null)
            {
                if (_beamHit)
                {
                    var pulse = (Mathf.Sin(Time.unscaledTime * 5.5f) + 1f) * 0.5f;
                    var color = _targetGlow.color;
                    color.a = 0.22f + 0.18f * pulse;
                    _targetGlow.color = color;
                    if (_targetMarker != null)
                    {
                        _targetMarker.rectTransform.localScale =
                            Vector3.one * (1f + 0.07f * pulse);
                        _targetMarker.color = Color.Lerp(
                            SceneUi.ColLamp, Color.white, pulse * 0.65f);
                    }
                }
                else
                {
                    var color = _targetGlow.color;
                    color.a = 0f;
                    _targetGlow.color = color;
                    if (_targetMarker != null)
                    {
                        _targetMarker.rectTransform.localScale = Vector3.one;
                        _targetMarker.color = SceneUi.ColLamp;
                    }
                }
            }

            if (_errorFlashUntil > 0f)
            {
                if (Time.unscaledTime < _errorFlashUntil)
                {
                    ApplyBeamColor(ErrorBeamColor);
                }
                else
                {
                    _errorFlashUntil = 0f;
                    ApplyBeamColor(BeamColor);
                }
            }
        }

        private void Rotate(int mirrorIndex)
        {
            if (_orientations == null || mirrorIndex < 0 || mirrorIndex >= _orientations.Length)
            {
                return;
            }
            _orientations[mirrorIndex] = _orientations[mirrorIndex] == "/" ? "\\" : "/";
            if (mirrorIndex < _mirrorTargetAngles.Count)
            {
                _mirrorTargetAngles[mirrorIndex] = OrientationAngle(_orientations[mirrorIndex]);
            }
            RefreshLight();
        }

        private void RefreshLight()
        {
            for (var i = 0; i < _cellImages.Count; i++)
            {
                if (_cellImages[i] != null)
                {
                    _cellImages[i].color = CellColor;
                }
                if (i < _beamTexts.Count && _beamTexts[i] != null)
                {
                    _beamTexts[i].text = "";
                }
                if (i < _beamInImages.Count && _beamInImages[i] != null)
                {
                    _beamInImages[i].gameObject.SetActive(false);
                }
                if (i < _beamOutImages.Count && _beamOutImages[i] != null)
                {
                    _beamOutImages[i].gameObject.SetActive(false);
                }
            }

            var hit = MirrorLightSolver.Trace(_params, _orientations, _path);
            for (var i = 0; i < _path.Count; i++)
            {
                var step = _path[i];
                var index = (step.row * _cols) + step.col;
                if (index < 0 || index >= _cellImages.Count)
                {
                    continue;
                }
                if (_cellImages[index] != null)
                {
                    _cellImages[index].color = BeamCellColor;
                }
                if (index < _beamTexts.Count && _beamTexts[index] != null)
                {
                    _beamTexts[index].text = MirrorLightSolver.ArrowGlyph(step.dir);
                }

                var incoming = DirectionVector(step.dir);
                if (incoming.sqrMagnitude < 0.01f)
                {
                    continue;
                }
                var mirrorIndex = _mirrorByCell[index];
                var outgoingDirection = step.dir;
                if (mirrorIndex >= 0 && mirrorIndex < _orientations.Length)
                {
                    outgoingDirection = MirrorLightSolver.ReflectDirection(
                        step.dir, _orientations[mirrorIndex]);
                }
                var outgoing = DirectionVector(outgoingDirection);
                var atTarget = IsTarget(step.row, step.col);

                SetBeamSegment(index < _beamInImages.Count ? _beamInImages[index] : null,
                    incoming * -_beamHalf, Vector2.zero);
                SetBeamSegment(index < _beamOutImages.Count ? _beamOutImages[index] : null,
                    Vector2.zero, atTarget ? Vector2.zero : outgoing * _beamHalf);
            }

            _beamHit = hit;
            if (hit)
            {
                ShowFeedback("光束照到了目标镜片，按下确认。", true);
            }
            else
            {
                ClearFeedback();
            }
            ApplyBeamColor(_errorFlashUntil > Time.unscaledTime ? ErrorBeamColor : BeamColor);
        }

        private void SetBeamSegment(Image image, Vector2 from, Vector2 to)
        {
            if (image == null)
            {
                return;
            }
            var delta = to - from;
            if (delta.sqrMagnitude < 0.01f)
            {
                image.gameObject.SetActive(false);
                return;
            }
            image.gameObject.SetActive(true);
            var rect = image.rectTransform;
            rect.anchoredPosition = (from + to) * 0.5f;
            rect.sizeDelta = new Vector2(delta.magnitude, _beamThickness);
            rect.localEulerAngles = new Vector3(
                0f, 0f, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
        }

        private void ApplyBeamColor(Color color)
        {
            for (var i = 0; i < _beamInImages.Count; i++)
            {
                if (_beamInImages[i] != null)
                {
                    _beamInImages[i].color = color;
                }
            }
            for (var i = 0; i < _beamOutImages.Count; i++)
            {
                if (_beamOutImages[i] != null)
                {
                    _beamOutImages[i].color = color;
                }
            }
            for (var i = 0; i < _beamTexts.Count; i++)
            {
                if (_beamTexts[i] != null)
                {
                    _beamTexts[i].color = color;
                }
            }
        }

        public override void OnRejected()
        {
            _errorFlashUntil = Time.unscaledTime + 0.35f;
            ApplyBeamColor(ErrorBeamColor);
        }

        private bool IsStart(int row, int col)
        {
            return _params != null && _params.start != null &&
                   _params.start.row == row && _params.start.col == col;
        }

        private bool IsTarget(int row, int col)
        {
            return _params != null && _params.target != null &&
                   _params.target.row == row && _params.target.col == col;
        }

        private string StartDirection()
        {
            return _params == null || _params.start == null ? "E" : _params.start.dir;
        }

        public override string[] CollectAnswer()
        {
            var result = new string[_orientations.Length];
            for (var i = 0; i < _orientations.Length; i++)
            {
                result[i] = _orientations[i];
            }
            return result;
        }
    }
}
