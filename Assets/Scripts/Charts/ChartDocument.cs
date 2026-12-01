using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

/// <summary>
/// 谱面存档的纯数据模型（JSON 真源）。字段以 camelCase 输出，
/// 枚举以字符串输出（如 "Jump" / "Normal" / "ScreenShake"）。
/// 只依赖现有枚举，不依赖 UnityEngine，便于未来由外部工具解析与生成。
/// </summary>
public sealed class ChartDocument
{
    public int schemaVersion = 1;
    public ChartSongInfo song = new ChartSongInfo();
    public List<ChartBpmSegment> bpm = new List<ChartBpmSegment>();
    public List<ChartNode> nodes = new List<ChartNode>();
    public List<ChartVfxEvent> vfx = new List<ChartVfxEvent>();
    public ChartRhythmSegments rhythmSegments = new ChartRhythmSegments();
}

public sealed class ChartSongInfo
{
    public string id;
    public string clip;
    public int chartOffsetMilliseconds;
}

/// <summary>BPM 时间轴的一段，与 BpmSegment 对应。首段 beat 必须为 0。</summary>
public sealed class ChartBpmSegment
{
    public float beat;
    public float bpm = 120f;
    public float speed = 5f;
}

/// <summary>
/// 扁平化节点，与 NodeData / NodeMarker 对应。
/// X 由 beat + speed 派生（ChartPlayer.XAtBeat），因此只显式存 positionY。
/// </summary>
public sealed class ChartNode
{
    public float beat;
    public int order;
    public NodeAction action = NodeAction.Jump;
    public NodeGravity gravity = NodeGravity.None;
    public bool auto;
    public bool visible = true;
    public float strength;
    public float positionY;
    public string segmentTemplateId;
    public string segmentInstanceId;
    public int segmentTemplateNodeIndex = -1;
}

/// <summary>视效事件，与 StageVfxEvent 对应。</summary>
public sealed class ChartVfxEvent
{
    public float beat;
    public StageVfxEventKind kind = StageVfxEventKind.ScreenShake;
    public float durationBeats = 1f;
    public float strength = 0.25f;
    public float frequency = 1f;
    public float positionX;
    public float positionY;
    public float enterSeconds;
    public float leaveSeconds;
    public float rotationAngle;
    public bool counterClockwise;
    public float rotationDuration;
    public string segmentTemplateId;
    public string segmentInstanceId;
    public int segmentTemplateVfxIndex = -1;
}

public sealed class ChartRhythmSegments
{
    public List<ChartSegmentTemplate> templates = new List<ChartSegmentTemplate>();
    public List<ChartRhythmSegmentInstance> instances = new List<ChartRhythmSegmentInstance>();
}

public sealed class ChartSegmentTemplate
{
    public string id;
    public string name = "段落";
    public float durationBeats;
    public List<ChartSegmentNode> nodes = new List<ChartSegmentNode>();
    public List<ChartSegmentVfx> vfx = new List<ChartSegmentVfx>();
}

public sealed class ChartSegmentNode
{
    public float relativeBeat;
    public NodeAction action = NodeAction.Jump;
    public NodeGravity gravity = NodeGravity.None;
    public bool auto;
    public bool visible = true;
    public float strength;
    public float positionY;
}

public sealed class ChartSegmentVfx
{
    public float relativeBeat;
    public StageVfxEventKind kind = StageVfxEventKind.ScreenShake;
    public float durationBeats = 1f;
    public float strength = 0.25f;
    public float frequency = 1f;
    public float positionX;
    public float positionY;
    public float enterSeconds;
    public float leaveSeconds;
    public float rotationAngle;
    public bool counterClockwise;
    public float rotationDuration;
}

public sealed class ChartRhythmSegmentInstance
{
    public string templateId;
    public string instanceId;
    public float startBeat;
}

/// <summary>ChartDocument 与 JSON 字符串的互转（camelCase + 字符串枚举）。</summary>
public static class ChartJson
{
    private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
    {
        Formatting = Formatting.Indented,
        NullValueHandling = NullValueHandling.Ignore,
        ContractResolver = new CamelCasePropertyNamesContractResolver(),
        Converters = { new StringEnumConverter() }
    };

    public static string Serialize(ChartDocument document) =>
        JsonConvert.SerializeObject(document, Settings);

    public static ChartDocument Deserialize(string json) =>
        JsonConvert.DeserializeObject<ChartDocument>(json, Settings);
}
