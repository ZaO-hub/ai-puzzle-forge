using System;

namespace PuzzleForge.Night
{
    // SceneScript v1 DTOs.
    //
    // These types are deliberately JsonUtility-friendly:
    //   * public fields only, no properties
    //   * snake_case JSON names match exactly
    //   * no dictionaries, no polymorphism, no nullable value types
    //   * "params" is represented by the C# keyword-escaped field @params
    //
    // Contract: docs/work-packages/00-shared-contracts.md §6.

    [Serializable]
    public class SceneScript
    {
        public int schema_version;
        public string script_id;
        public string template_id;
        public string title;
        public int cycle;
        public int day;
        public int tier;
        public string theme;
        public int estimated_seconds;

        public Room[] rooms = new Room[0];
        public ItemModel[] items = new ItemModel[0];
        public Mechanism[] mechanisms = new Mechanism[0];
        public SceneClue[] clues = new SceneClue[0];
        public string[] goals = new string[0];
        public Narrative narrative = new Narrative();
        public MetaModel meta = new MetaModel();
    }

    [Serializable]
    public class Room
    {
        public string id;
        public string name;
        public string background;
        public Hotspot[] hotspots = new Hotspot[0];
    }

    [Serializable]
    public class Hotspot
    {
        public string id;
        public string label;
        public string kind;
        public string mechanism_id;
        public float[] rect = new float[0];
        public VisualModel visual;
        public string[] requires = new string[0];
        public string[] forbids = new string[0];
        public Effect[] effects = new Effect[0];
        public Rule[] rules = new Rule[0];
        public string message;
        public string reject_message;
    }

    [Serializable]
    public class VisualModel
    {
        public string shape;
        public string color;
        public float rotation;
        public string glyph;
        public int glyph_size;

        // Optional multi-part recipe. When non-empty the single shape fields are
        // ignored and these parts are drawn in array order (later parts on top).
        public VisualPart[] parts = new VisualPart[0];
    }

    /// <summary>
    /// One procedural primitive inside a hotspot. offset/size are in reference
    /// pixels (1920x1080 canvas), relative to the hotspot rect centre.
    /// </summary>
    [Serializable]
    public class VisualPart
    {
        public string shape;
        public string color;
        public float rotation;
        public string glyph;
        public int glyph_size;
        public float[] offset = new float[0];
        public float[] size = new float[0];
    }

    [Serializable]
    public class Rule
    {
        public string[] requires = new string[0];
        public string[] forbids = new string[0];
        public string[] accepts = new string[0];
        public Effect[] effects = new Effect[0];
    }

    [Serializable]
    public class Effect
    {
        public string op;
        public string item;
        public string flag;
        public string text;
        public string clue;
    }

    [Serializable]
    public class ItemModel
    {
        public string id;
        public string label;
        public string glyph;
        public string description;
    }

    [Serializable]
    public class SceneClue
    {
        public string id;
        public string title;
        public string text;
        public string source;
        public string mechanism_id;
    }

    [Serializable]
    public class Mechanism
    {
        public string id;
        public string type;

        // Optional id of the selected layout_bank entry (for diagnostics).
        public string layout_id;

        // JSON key is "params".
        public MechanismParams @params;

        public string[] answer = new string[0];

        // Optional short clue lines displayed next to the panel. They are
        // generated from the answer as a transformation, not as a raw copy.
        public string[] clue = new string[0];

        public Reward reward = new Reward();
        public string reject_message;
    }

    // Union of the P1 mechanism parameter shapes. JsonUtility fills only the
    // fields present in the JSON; the mechanism type decides which are valid.
    [Serializable]
    public class MechanismParams
    {
        // symbol_lock
        public int slots;
        public string[] symbols = new string[0];

        // switch_sequence
        public SwitchModel[] switches = new SwitchModel[0];
        public int length;

        // slider
        public float min;
        public float max;
        public float step;
        public string label;
        public string unit;

        // mirror_light
        public int cols;
        public int rows;
        public MirrorStart start;
        public MirrorPoint target;
        public MirrorCell[] mirrors = new MirrorCell[0];
    }

    [Serializable]
    public class SwitchModel
    {
        public string id;
        public string label;
    }

    [Serializable]
    public class MirrorStart
    {
        public int row;
        public int col;
        public string dir;
    }

    [Serializable]
    public class MirrorPoint
    {
        public int row;
        public int col;
    }

    [Serializable]
    public class MirrorCell
    {
        public string id;
        public int row;
        public int col;
        public string label;
    }

    [Serializable]
    public class Reward
    {
        public string[] flags = new string[0];
        public string[] items = new string[0];
        public string message;
    }

    [Serializable]
    public class Narrative
    {
        public string intro;
        public string outro;
        public string memory;
        public string[] hints = new string[0];
    }

    [Serializable]
    public class MetaModel
    {
        public int step_count;
        public int room_count;
        public int hotspot_count;
        public int distractor_count;
        public string source;
        public string model;
    }
}
