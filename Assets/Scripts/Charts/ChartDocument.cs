using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

/// <summary>
/// 谱面存档的纯数据模型（JSON 真源）。字段以 camelCase 输出，
/// 枚举以字符串输出（如 "Jump" / "Normal" / "ScreenShake"）。
/// 只依赖现有枚举，不依赖 UnityEngine，便于未来由外部工具解析与生成。
/// </summary>
public sealed class ChartDocument
{
    public int schemaVersion = 2;
    public ChartSongInfo song = new ChartSongInfo();
    public List<ChartBpmSegment> bpm = new List<ChartBpmSegment>();
    public List<ChartNode> nodes = new List<ChartNode>();
    public List<ChartVfxEvent> vfx = new List<ChartVfxEvent>();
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
    public NodeTapMode tapMode = NodeTapMode.Tap;
    public float strength;
    public float positionY;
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
    public float enterBeats;
    public float leaveBeats;
    public float rotationAngle;
    public bool counterClockwise;
    public float rotationBeats;
    public float orthographicSize = 5f;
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

    public static ChartDocument Deserialize(string json)
    {
        JObject root = JObject.Parse(json);
        Migrate(root);
        return root.ToObject<ChartDocument>(JsonSerializer.Create(Settings));
    }

    private static void Migrate(JObject root)
    {
        int version = root.Value<int?>("schemaVersion") ?? 0;
        if (version >= 2)
            return;

        // v1 → v2：镜头事件的秒数单位改为 beat 单位（字段改名，数值不变）。
        if (root["vfx"] is JArray vfx)
        {
            foreach (JToken token in vfx)
            {
                if (!(token is JObject item))
                    continue;
                Rename(item, "enterSeconds", "enterBeats");
                Rename(item, "leaveSeconds", "leaveBeats");
                Rename(item, "rotationDuration", "rotationBeats");
            }
        }

        root["schemaVersion"] = 2;
    }

    private static void Rename(JObject item, string from, string to)
    {
        JToken value = item[from];
        if (value == null)
            return;
        item[to] = value;
        item.Remove(from);
    }
}
