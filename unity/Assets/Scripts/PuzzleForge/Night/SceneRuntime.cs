using System;
using System.Collections.Generic;
using System.Globalization;

namespace PuzzleForge.Night
{
    /// <summary>Event emitted by <see cref="SceneRuntime"/> for M2 telemetry mapping.</summary>
    [Serializable]
    public class SceneEvent
    {
        // hotspot_clicked / item_picked / item_used / mechanism_attempt /
        // mechanism_solved / hint_opened / day_completed
        public string type;
        public string hotspot_id;
        public string item_id;
        public string mechanism_id;
        public bool correct;
        public int value;          // hint level / attempt no
        public float seconds;
    }

    /// <summary>Serializable runtime snapshot. Only the four contract fields.</summary>
    [Serializable]
    public class SceneState
    {
        public string[] flags = new string[0];
        public string[] inventory = new string[0];
        public string selected_item;
        public string[] solved_mechanisms = new string[0];
        public string[] clues = new string[0];
    }

    public class SceneInteractionResult
    {
        public bool Handled;
        public bool MechanismOpened;
        public Mechanism Mechanism;
        public string Message;
        public bool CompletedNow;
    }

    public class SceneSubmitResult
    {
        public bool Correct;
        public string Message;
        public bool CompletedNow;
    }

    /// <summary>
    /// Pure data/rule runtime for SceneScript v1. It owns state only; rendering is
    /// the job of <see cref="SceneView"/>. M2 consumes events and snapshots.
    /// </summary>
    public class SceneRuntime
    {
        private readonly HashSet<string> _flags = new HashSet<string>();
        private readonly List<string> _inventory = new List<string>();
        private readonly HashSet<string> _solved = new HashSet<string>();
        private readonly HashSet<string> _clues = new HashSet<string>();
        private readonly Dictionary<string, int> _attempts = new Dictionary<string, int>();

        private SceneScript _script;
        private string _selectedItem;
        private string _lastMessage = "";
        private int _hintsUsed;
        private string _openMechanismId;
        private DateTime _openMechanismAtUtc;
        private DateTime _loadedAtUtc;
        private bool _completionEmitted;

        public event Action<SceneEvent> OnEvent;

        /// <summary>
        /// Raised after Load replaces the active script, so an attached view can rebuild.
        /// Not part of the SceneEvent dictionary; it is a C# lifecycle hook.
        /// </summary>
        public event Action<SceneScript> OnScriptLoaded;

        /// <summary>
        /// Raised whenever flags/inventory/selection/hints/completion may have changed
        /// (including Load, Reset and Restore). M2 can use it to refresh a view.
        /// </summary>
        public event Action OnStateChanged;

        public SceneScript Script { get { return _script; } }
        public bool Loaded { get { return _script != null; } }
        public bool Completed { get; private set; }
        public string SelectedItem { get { return _selectedItem; } }
        public string LastMessage { get { return _lastMessage; } }
        public int HintsUsed { get { return _hintsUsed; } }

        public int HintsTotal
        {
            get
            {
                if (_script == null || _script.narrative == null || _script.narrative.hints == null)
                {
                    return 0;
                }
                return _script.narrative.hints.Length;
            }
        }

        /// <summary>Hint texts that have not been revealed yet, in script order.</summary>
        public string[] PendingHints
        {
            get
            {
                if (_script == null || _script.narrative == null || _script.narrative.hints == null)
                {
                    return new string[0];
                }
                var hints = _script.narrative.hints;
                if (_hintsUsed >= hints.Length)
                {
                    return new string[0];
                }
                var pending = new string[hints.Length - _hintsUsed];
                Array.Copy(hints, _hintsUsed, pending, 0, pending.Length);
                return pending;
            }
        }

        // ------------------------------------------------------------- lifecycle

        public void Load(SceneScript script)
        {
            if (script == null)
            {
                throw new ArgumentNullException("script");
            }

            _script = script;
            ResetInternal();

            var loaded = OnScriptLoaded;
            if (loaded != null)
            {
                loaded(script);
            }
            RaiseStateChanged();
        }

        /// <summary>Clear all progress but keep the loaded script and event subscribers.</summary>
        public void Reset()
        {
            ResetInternal();
            RaiseStateChanged();
        }

        private void ResetInternal()
        {
            _flags.Clear();
            _inventory.Clear();
            _solved.Clear();
            _clues.Clear();
            _attempts.Clear();
            _selectedItem = null;
            _lastMessage = "";
            _hintsUsed = 0;
            _openMechanismId = null;
            _openMechanismAtUtc = DateTime.MinValue;
            _loadedAtUtc = DateTime.UtcNow;
            Completed = false;
            _completionEmitted = false;
        }

        public SceneState Snapshot()
        {
            var solved = new List<string>();
            if (_script != null && _script.mechanisms != null)
            {
                for (var i = 0; i < _script.mechanisms.Length; i++)
                {
                    var mechanism = _script.mechanisms[i];
                    if (mechanism != null && !string.IsNullOrEmpty(mechanism.id) && _solved.Contains(mechanism.id))
                    {
                        solved.Add(mechanism.id);
                    }
                }
            }

            var clues = new List<string>();
            if (_script != null && _script.clues != null)
            {
                for (var i = 0; i < _script.clues.Length; i++)
                {
                    var clue = _script.clues[i];
                    if (clue != null && !string.IsNullOrEmpty(clue.id) && _clues.Contains(clue.id))
                    {
                        clues.Add(clue.id);
                    }
                }
            }

            return new SceneState
            {
                flags = new List<string>(_flags).ToArray(),
                inventory = _inventory.ToArray(),
                selected_item = _selectedItem,
                solved_mechanisms = solved.ToArray(),
                clues = clues.ToArray()
            };
        }

        /// <summary>
        /// Restore a snapshot without emitting events. Hint progress and per-mechanism
        /// attempt counters are not part of SceneState; M2 keeps those through events.
        /// </summary>
        public void Restore(SceneState state)
        {
            if (_script == null)
            {
                throw new InvalidOperationException("Load a SceneScript before restoring state.");
            }
            if (state == null)
            {
                throw new ArgumentNullException("state");
            }

            _flags.Clear();
            if (state.flags != null)
            {
                for (var i = 0; i < state.flags.Length; i++)
                {
                    if (!string.IsNullOrEmpty(state.flags[i]))
                    {
                        _flags.Add(state.flags[i]);
                    }
                }
            }

            _inventory.Clear();
            if (state.inventory != null)
            {
                for (var i = 0; i < state.inventory.Length; i++)
                {
                    var id = state.inventory[i];
                    if (!string.IsNullOrEmpty(id) && !_inventory.Contains(id))
                    {
                        _inventory.Add(id);
                    }
                }
            }

            _selectedItem = state.selected_item;
            if (string.IsNullOrEmpty(_selectedItem) || !_inventory.Contains(_selectedItem))
            {
                _selectedItem = null;
            }

            _solved.Clear();
            if (state.solved_mechanisms != null)
            {
                for (var i = 0; i < state.solved_mechanisms.Length; i++)
                {
                    var id = state.solved_mechanisms[i];
                    if (!string.IsNullOrEmpty(id) && GetMechanism(id) != null)
                    {
                        _solved.Add(id);
                    }
                }
            }

            _clues.Clear();
            if (state.clues != null)
            {
                for (var i = 0; i < state.clues.Length; i++)
                {
                    var id = state.clues[i];
                    if (!string.IsNullOrEmpty(id) && GetClueModel(id) != null)
                    {
                        _clues.Add(id);
                    }
                }
            }

            _attempts.Clear();
            _hintsUsed = 0;
            _openMechanismId = null;
            _openMechanismAtUtc = DateTime.MinValue;
            _lastMessage = "";
            Completed = AreAllGoalsSet();
            // Restoring a completed save must not fire day_completed a second time.
            _completionEmitted = Completed;
            RaiseStateChanged();
        }

        // -------------------------------------------------------------- selection

        public bool SelectItem(string itemId)
        {
            if (string.IsNullOrEmpty(itemId) || !_inventory.Contains(itemId))
            {
                return false;
            }
            _selectedItem = itemId;
            RaiseStateChanged();
            return true;
        }

        public void ClearSelection()
        {
            if (_selectedItem != null)
            {
                _selectedItem = null;
                RaiseStateChanged();
            }
        }

        // -------------------------------------------------------------- queries

        public bool IsMechanismSolved(string mechanismId)
        {
            return !string.IsNullOrEmpty(mechanismId) && _solved.Contains(mechanismId);
        }

        public bool HasFlag(string flag)
        {
            return !string.IsNullOrEmpty(flag) && _flags.Contains(flag);
        }

        public bool HasItem(string itemId)
        {
            return !string.IsNullOrEmpty(itemId) && _inventory.Contains(itemId);
        }

        public Hotspot FindHotspot(string hotspotId)
        {
            if (_script == null || _script.rooms == null || string.IsNullOrEmpty(hotspotId))
            {
                return null;
            }
            for (var r = 0; r < _script.rooms.Length; r++)
            {
                var room = _script.rooms[r];
                if (room == null || room.hotspots == null)
                {
                    continue;
                }
                for (var h = 0; h < room.hotspots.Length; h++)
                {
                    var hotspot = room.hotspots[h];
                    if (hotspot != null && hotspot.id == hotspotId)
                    {
                        return hotspot;
                    }
                }
            }
            return null;
        }

        public Mechanism GetMechanism(string mechanismId)
        {
            if (_script == null || _script.mechanisms == null || string.IsNullOrEmpty(mechanismId))
            {
                return null;
            }
            for (var i = 0; i < _script.mechanisms.Length; i++)
            {
                var mechanism = _script.mechanisms[i];
                if (mechanism != null && mechanism.id == mechanismId)
                {
                    return mechanism;
                }
            }
            return null;
        }

        public ItemModel GetItemModel(string itemId)
        {
            if (_script == null || _script.items == null || string.IsNullOrEmpty(itemId))
            {
                return null;
            }
            for (var i = 0; i < _script.items.Length; i++)
            {
                var item = _script.items[i];
                if (item != null && item.id == itemId)
                {
                    return item;
                }
            }
            return null;
        }

        public SceneClue GetClueModel(string clueId)
        {
            if (_script == null || _script.clues == null || string.IsNullOrEmpty(clueId))
            {
                return null;
            }
            for (var i = 0; i < _script.clues.Length; i++)
            {
                var clue = _script.clues[i];
                if (clue != null && clue.id == clueId)
                {
                    return clue;
                }
            }
            return null;
        }

        public bool HasClue(string clueId)
        {
            return !string.IsNullOrEmpty(clueId) && _clues.Contains(clueId);
        }

        public int ClueTotal
        {
            get { return _script == null || _script.clues == null ? 0 : _script.clues.Length; }
        }

        public int CollectedClueCount { get { return _clues.Count; } }

        public bool IsHotspotVisible(string hotspotId)
        {
            return IsVisible(FindHotspot(hotspotId));
        }

        public bool IsVisible(Hotspot hotspot)
        {
            if (hotspot == null)
            {
                return false;
            }
            return ConditionsSatisfied(hotspot.requires, hotspot.forbids);
        }

        private bool ConditionsSatisfied(string[] requires, string[] forbids)
        {
            if (requires != null)
            {
                for (var i = 0; i < requires.Length; i++)
                {
                    if (!_flags.Contains(requires[i]))
                    {
                        return false;
                    }
                }
            }
            if (forbids != null)
            {
                for (var i = 0; i < forbids.Length; i++)
                {
                    if (_flags.Contains(forbids[i]))
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        private bool AreAllGoalsSet()
        {
            if (_script == null || _script.goals == null || _script.goals.Length == 0)
            {
                return false;
            }
            for (var i = 0; i < _script.goals.Length; i++)
            {
                if (!_flags.Contains(_script.goals[i]))
                {
                    return false;
                }
            }
            return true;
        }

        // -------------------------------------------------------------- interaction

        /// <summary>
        /// Handle a hotspot click. For mechanism hotspots the returned result has
        /// MechanismOpened = true and the caller must show a panel, then submit the
        /// answer through <see cref="SubmitMechanism"/>.
        /// </summary>
        public SceneInteractionResult Interact(string hotspotId)
        {
            var result = new SceneInteractionResult();
            if (_script == null)
            {
                return result;
            }

            var hotspot = FindHotspot(hotspotId);
            if (hotspot == null || !IsVisible(hotspot))
            {
                return result;
            }

            result.Handled = true;
            Emit(new SceneEvent
            {
                type = "hotspot_clicked",
                hotspot_id = hotspot.id,
                item_id = _selectedItem
            });

            switch (hotspot.kind)
            {
                case "pickup":
                    InteractPassive(hotspot);
                    break;

                case "use_target":
                    InteractUseTarget(hotspot);
                    break;

                case "mechanism":
                    InteractMechanism(hotspot, result);
                    break;

                case "inspect":
                case "goal":
                default:
                    InteractPassive(hotspot);
                    break;
            }

            result.Message = _lastMessage;
            if (!result.MechanismOpened)
            {
                result.CompletedNow = CheckCompletion();
            }
            RaiseStateChanged();
            return result;
        }

        private void InteractPassive(Hotspot hotspot)
        {
            var messageFromEffect = ApplyEffects(hotspot.effects, hotspot.id, null);
            if (!messageFromEffect && !string.IsNullOrEmpty(hotspot.message))
            {
                SetMessage(hotspot.message);
            }
        }

        private void InteractUseTarget(Hotspot hotspot)
        {
            var selectedAtClick = _selectedItem;
            var rule = FindMatchingRule(hotspot, selectedAtClick);

            if (rule != null)
            {
                if (!string.IsNullOrEmpty(selectedAtClick))
                {
                    Emit(new SceneEvent
                    {
                        type = "item_used",
                        hotspot_id = hotspot.id,
                        item_id = selectedAtClick,
                        correct = RuleAccepts(rule, selectedAtClick)
                    });
                }

                var messageFromEffect = ApplyEffects(rule.effects, hotspot.id, selectedAtClick);
                if (!messageFromEffect && !string.IsNullOrEmpty(hotspot.message))
                {
                    SetMessage(hotspot.message);
                }
                return;
            }

            if (!string.IsNullOrEmpty(selectedAtClick))
            {
                Emit(new SceneEvent
                {
                    type = "item_used",
                    hotspot_id = hotspot.id,
                    item_id = selectedAtClick,
                    correct = false
                });
                SetMessage(FirstNonEmpty(hotspot.reject_message, hotspot.message, "这样用不上。"));
            }
            else
            {
                if (!string.IsNullOrEmpty(hotspot.message))
                {
                    SetMessage(hotspot.message);
                }
            }
        }

        private void InteractMechanism(Hotspot hotspot, SceneInteractionResult result)
        {
            var mechanism = GetMechanism(hotspot.mechanism_id);
            if (mechanism == null)
            {
                SetMessage("机关配置缺失。");
                return;
            }
            if (_solved.Contains(mechanism.id))
            {
                SetMessage(mechanism.reward != null && !string.IsNullOrEmpty(mechanism.reward.message)
                    ? mechanism.reward.message
                    : "这个机关已经解开了。");
                return;
            }

            BeginMechanismSession(mechanism.id);
            result.Mechanism = mechanism;
            result.MechanismOpened = true;
        }

        /// <summary>Open a mechanism directly (without emitting hotspot_clicked).</summary>
        public bool TryOpenMechanism(string hotspotId, out Mechanism mechanism)
        {
            mechanism = null;
            if (_script == null)
            {
                return false;
            }

            var hotspot = FindHotspot(hotspotId);
            if (hotspot == null || hotspot.kind != "mechanism" || !IsVisible(hotspot))
            {
                return false;
            }

            mechanism = GetMechanism(hotspot.mechanism_id);
            if (mechanism == null || _solved.Contains(mechanism.id))
            {
                mechanism = null;
                return false;
            }

            BeginMechanismSession(mechanism.id);
            return true;
        }

        private void BeginMechanismSession(string mechanismId)
        {
            _openMechanismId = mechanismId;
            _openMechanismAtUtc = DateTime.UtcNow;
        }

        private Rule FindMatchingRule(Hotspot hotspot, string selectedItem)
        {
            if (hotspot == null || hotspot.rules == null)
            {
                return null;
            }
            for (var i = 0; i < hotspot.rules.Length; i++)
            {
                var rule = hotspot.rules[i];
                if (rule == null)
                {
                    continue;
                }
                if (!ConditionsSatisfied(rule.requires, rule.forbids))
                {
                    continue;
                }
                if (rule.accepts == null || rule.accepts.Length == 0)
                {
                    return rule;
                }
                if (!string.IsNullOrEmpty(selectedItem) && Contains(rule.accepts, selectedItem))
                {
                    return rule;
                }
            }
            return null;
        }

        private static bool RuleAccepts(Rule rule, string itemId)
        {
            return rule != null && rule.accepts != null && !string.IsNullOrEmpty(itemId) &&
                   Contains(rule.accepts, itemId);
        }

        // ------------------------------------------------------------- mechanisms

        /// <summary>
        /// Validate an answer against the script's stored answer and apply the reward
        /// exactly once. Attempt events are emitted even when the answer is wrong.
        /// </summary>
        public SceneSubmitResult SubmitMechanism(string mechanismId, string[] answer)
        {
            var result = new SceneSubmitResult();
            var mechanism = GetMechanism(mechanismId);
            if (mechanism == null)
            {
                result.Message = "机关不存在。";
                return result;
            }

            if (_solved.Contains(mechanism.id))
            {
                result.Message = mechanism.reward != null && !string.IsNullOrEmpty(mechanism.reward.message)
                    ? mechanism.reward.message
                    : "这个机关已经解开了。";
                return result;
            }

            int attemptNo;
            _attempts.TryGetValue(mechanism.id, out attemptNo);
            attemptNo++;
            _attempts[mechanism.id] = attemptNo;

            var seconds = 0f;
            if (_openMechanismId == mechanism.id)
            {
                seconds = (float)(DateTime.UtcNow - _openMechanismAtUtc).TotalSeconds;
                if (seconds < 0f)
                {
                    seconds = 0f;
                }
            }

            var correct = IsAnswerCorrect(mechanism, answer);
            Emit(new SceneEvent
            {
                type = "mechanism_attempt",
                mechanism_id = mechanism.id,
                correct = correct,
                value = attemptNo,
                seconds = seconds
            });

            if (!correct)
            {
                SetMessage(FirstNonEmpty(mechanism.reject_message, "机关没有反应，答案不对。"));
                result.Message = _lastMessage;
                RaiseStateChanged();
                return result;
            }

            _solved.Add(mechanism.id);
            if (_openMechanismId == mechanism.id)
            {
                _openMechanismId = null;
                _openMechanismAtUtc = DateTime.MinValue;
            }

            var reward = ApplyReward(mechanism);
            if (!reward.messageFromEffect)
            {
                SetMessage("机关解开了。");
            }

            Emit(new SceneEvent
            {
                type = "mechanism_solved",
                mechanism_id = mechanism.id,
                correct = true,
                value = attemptNo,
                seconds = seconds
            });

            result.Correct = true;
            result.Message = _lastMessage;
            result.CompletedNow = CheckCompletion();
            RaiseStateChanged();
            return result;
        }

        public bool IsAnswerCorrect(Mechanism mechanism, string[] answer)
        {
            if (mechanism == null || mechanism.answer == null || answer == null)
            {
                return false;
            }
            if (mechanism.type == "slider")
            {
                if (answer.Length == 0 || mechanism.answer.Length == 0)
                {
                    return false;
                }
                double expected;
                double actual;
                if (!double.TryParse(mechanism.answer[0], NumberStyles.Float, CultureInfo.InvariantCulture, out expected))
                {
                    return false;
                }
                if (!double.TryParse(answer[0], NumberStyles.Float, CultureInfo.InvariantCulture, out actual))
                {
                    return false;
                }
                var tolerance = Math.Max(0.0001d, Math.Abs(expected) * 0.000001d);
                return Math.Abs(expected - actual) <= tolerance;
            }

            if (answer.Length != mechanism.answer.Length)
            {
                return false;
            }
            for (var i = 0; i < answer.Length; i++)
            {
                if (!string.Equals((answer[i] ?? "").Trim(), (mechanism.answer[i] ?? "").Trim(), StringComparison.Ordinal))
                {
                    return false;
                }
            }
            return true;
        }

        private struct RewardOutcome
        {
            public bool messageFromEffect;
        }

        private RewardOutcome ApplyReward(Mechanism mechanism)
        {
            var outcome = new RewardOutcome();
            var reward = mechanism.reward;
            if (reward == null)
            {
                return outcome;
            }

            var sourceHotspotId = FindHotspotIdByMechanism(mechanism.id);
            if (reward.flags != null)
            {
                for (var i = 0; i < reward.flags.Length; i++)
                {
                    if (!string.IsNullOrEmpty(reward.flags[i]))
                    {
                        _flags.Add(reward.flags[i]);
                    }
                }
            }
            if (reward.items != null)
            {
                for (var i = 0; i < reward.items.Length; i++)
                {
                    var itemId = reward.items[i];
                    if (string.IsNullOrEmpty(itemId))
                    {
                        continue;
                    }
                    if (AddItem(itemId))
                    {
                        EmitItemPicked(itemId, sourceHotspotId);
                    }
                }
            }
            if (!string.IsNullOrEmpty(reward.message))
            {
                SetMessage(reward.message);
                outcome.messageFromEffect = true;
            }
            return outcome;
        }

        private string FindHotspotIdByMechanism(string mechanismId)
        {
            if (_script == null || _script.rooms == null)
            {
                return null;
            }
            for (var r = 0; r < _script.rooms.Length; r++)
            {
                var room = _script.rooms[r];
                if (room == null || room.hotspots == null)
                {
                    continue;
                }
                for (var h = 0; h < room.hotspots.Length; h++)
                {
                    var hotspot = room.hotspots[h];
                    if (hotspot != null && hotspot.kind == "mechanism" && hotspot.mechanism_id == mechanismId)
                    {
                        return hotspot.id;
                    }
                }
            }
            return null;
        }

        // ---------------------------------------------------------------- effects

        /// <summary>Apply effects in order. Returns true when a message effect supplied the status text.</summary>
        private bool ApplyEffects(Effect[] effects, string sourceHotspotId, string selectedItem)
        {
            var messageSet = false;
            if (effects == null)
            {
                return false;
            }

            for (var i = 0; i < effects.Length; i++)
            {
                var effect = effects[i];
                if (effect == null || string.IsNullOrEmpty(effect.op))
                {
                    continue;
                }

                switch (effect.op)
                {
                    case "give_item":
                        if (!string.IsNullOrEmpty(effect.item) && AddItem(effect.item))
                        {
                            EmitItemPicked(effect.item, sourceHotspotId);
                        }
                        break;

                    case "consume_item":
                        RemoveItem(effect.item);
                        break;

                    case "consume_selected":
                        if (!string.IsNullOrEmpty(selectedItem))
                        {
                            RemoveItem(selectedItem);
                        }
                        else if (!string.IsNullOrEmpty(_selectedItem))
                        {
                            RemoveItem(_selectedItem);
                        }
                        break;

                    case "set_flag":
                        if (!string.IsNullOrEmpty(effect.flag))
                        {
                            _flags.Add(effect.flag);
                        }
                        break;

                    case "clear_flag":
                        if (!string.IsNullOrEmpty(effect.flag))
                        {
                            _flags.Remove(effect.flag);
                        }
                        break;

                    case "add_clue":
                        if (!string.IsNullOrEmpty(effect.clue) && GetClueModel(effect.clue) != null)
                        {
                            _clues.Add(effect.clue);
                        }
                        break;

                    case "message":
                        if (!string.IsNullOrEmpty(effect.text))
                        {
                            SetMessage(effect.text);
                            messageSet = true;
                        }
                        break;
                }
            }
            return messageSet;
        }

        private bool AddItem(string itemId)
        {
            if (string.IsNullOrEmpty(itemId) || _inventory.Contains(itemId))
            {
                return false;
            }
            _inventory.Add(itemId);
            return true;
        }

        private void RemoveItem(string itemId)
        {
            if (string.IsNullOrEmpty(itemId))
            {
                return;
            }
            _inventory.Remove(itemId);
            if (_selectedItem == itemId)
            {
                _selectedItem = null;
            }
        }

        private void EmitItemPicked(string itemId, string hotspotId)
        {
            Emit(new SceneEvent
            {
                type = "item_picked",
                hotspot_id = hotspotId,
                item_id = itemId
            });
        }

        // ------------------------------------------------------------------ hints

        /// <summary>Reveal the next hint. Returns null when no hints remain.</summary>
        public string RequestHint()
        {
            if (_script == null || _script.narrative == null || _script.narrative.hints == null)
            {
                return null;
            }
            var hints = _script.narrative.hints;
            if (_hintsUsed >= hints.Length)
            {
                return null;
            }

            var hint = hints[_hintsUsed];
            _hintsUsed++;
            Emit(new SceneEvent
            {
                type = "hint_opened",
                value = _hintsUsed
            });
            RaiseStateChanged();
            return hint;
        }

        private bool CheckCompletion()
        {
            if (Completed || !AreAllGoalsSet())
            {
                return false;
            }

            Completed = true;
            if (!_completionEmitted)
            {
                _completionEmitted = true;
                Emit(new SceneEvent
                {
                    type = "day_completed",
                    seconds = (float)(DateTime.UtcNow - _loadedAtUtc).TotalSeconds
                });
            }
            return true;
        }

        private void SetMessage(string message)
        {
            _lastMessage = message ?? "";
        }

        private static string FirstNonEmpty(params string[] values)
        {
            if (values == null)
            {
                return "";
            }
            for (var i = 0; i < values.Length; i++)
            {
                if (!string.IsNullOrEmpty(values[i]))
                {
                    return values[i];
                }
            }
            return "";
        }

        private static bool Contains(string[] values, string value)
        {
            if (values == null)
            {
                return false;
            }
            for (var i = 0; i < values.Length; i++)
            {
                if (values[i] == value)
                {
                    return true;
                }
            }
            return false;
        }

        private void Emit(SceneEvent sceneEvent)
        {
            var handler = OnEvent;
            if (handler != null)
            {
                handler(sceneEvent);
            }
        }

        private void RaiseStateChanged()
        {
            var handler = OnStateChanged;
            if (handler != null)
            {
                handler();
            }
        }
    }
}
