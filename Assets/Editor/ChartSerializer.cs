using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 谱面 JSON 存档的导入导出：ChartDocument(JSON) ↔ 场景 NodeMarker + ChartPlayer 数据。
/// 采用「覆盖式」：导入会清空现有节点 / 视效 / 节奏段并重建；烘焙产物会被清空，需重新 Bake Stage。
/// 范围 = 节点 + BPM + 视效 + 节奏段 + 铺面偏移；舞台动画事件与 Tilemap 几何留在场景，不纳入 JSON。
/// </summary>
public static class ChartSerializer
{
    private const string DefaultNodePrefabPath = "Assets/Prefabs/Node.prefab";

    // ---------- 公开入口 ----------

    public static string Serialize(ChartPlayer player) =>
        ChartJson.Serialize(BuildDocument(player));

    [MenuItem("CONTEXT/ChartPlayer/导出 Chart JSON…")]
    private static void ExportContext(MenuCommand command)
    {
        if (command.context is ChartPlayer player)
            ExportDialog(player);
    }

    [MenuItem("CONTEXT/ChartPlayer/导入 Chart JSON…")]
    private static void ImportContext(MenuCommand command)
    {
        if (command.context is ChartPlayer player)
            ImportDialog(player);
    }

    [MenuItem("CONTEXT/ChartPlayer/导出到 Assets/Charts/ 目录")]
    private static void ExportProjectContext(MenuCommand command)
    {
        if (command.context is ChartPlayer player)
            ExportToChartsFolder(player);
    }

    [MenuItem("Window/Rhythm/导出选中 ChartPlayer JSON…")]
    private static void ExportSelected() => ExportDialog(ResolveSelected());

    [MenuItem("Window/Rhythm/导入 Chart JSON 到选中 ChartPlayer…")]
    private static void ImportSelected() => ImportDialog(ResolveSelected());

    private static void ExportDialog(ChartPlayer player)
    {
        if (player == null) return;

        string defaultName = SanitizeFileName(BuildDocumentId(player));
        string path = EditorUtility.SaveFilePanel(
            "导出 Chart JSON", "Assets", defaultName + ".json", "json");
        if (string.IsNullOrEmpty(path)) return;

        File.WriteAllText(path, Serialize(player), new UTF8Encoding(false));
        Debug.Log($"[Chart] 已导出 {player.name} → {path}");
    }

    private static void ImportDialog(ChartPlayer player)
    {
        if (player == null) return;

        string path = EditorUtility.OpenFilePanel("导入 Chart JSON", "Assets", "json");
        if (string.IsNullOrEmpty(path)) return;

        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception e)
        {
            EditorUtility.DisplayDialog("导入失败", "无法读取文件：\n" + e.Message, "确定");
            return;
        }

        ChartDocument doc;
        try
        {
            doc = ChartJson.Deserialize(json);
        }
        catch (Exception e)
        {
            EditorUtility.DisplayDialog("导入失败", "JSON 解析失败：\n" + e.Message, "确定");
            return;
        }

        if (doc == null)
        {
            EditorUtility.DisplayDialog("导入失败", "JSON 内容为空或结构不完整。", "确定");
            return;
        }

        ApplyDocument(player, doc);
    }

    private static void ExportToChartsFolder(ChartPlayer player)
    {
        if (player == null) return;

        string id = SanitizeFileName(BuildDocumentId(player));
        string folder = Path.Combine(Application.dataPath, "Charts");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, id + ".json");

        File.WriteAllText(path, Serialize(player), new UTF8Encoding(false));
        AssetDatabase.Refresh();

        string relative = "Assets/Charts/" + id + ".json";
        TextAsset asset = AssetDatabase.LoadAssetAtPath<TextAsset>(relative);
        Debug.Log($"[Chart] 已导出到 {relative}");
        if (asset != null)
            EditorGUIUtility.PingObject(asset);
    }

    // ---------- 导出：场景 → ChartDocument ----------

    public static ChartDocument BuildDocument(ChartPlayer player)
    {
        var doc = new ChartDocument
        {
            schemaVersion = 1,
            song = new ChartSongInfo
            {
                id = BuildDocumentId(player),
                clip = player.Clip != null ? AssetDatabase.GetAssetPath(player.Clip) : null,
                chartOffsetMilliseconds = player.ChartOffsetMilliseconds
            }
        };

        if (player.BpmTimeline != null && player.BpmTimeline.segments != null)
        {
            foreach (BpmSegment segment in player.BpmTimeline.segments)
            {
                if (segment == null) continue;
                doc.bpm.Add(new ChartBpmSegment
                {
                    beat = segment.beat,
                    bpm = segment.bpm,
                    speed = segment.speed
                });
            }
        }

        foreach (NodeMarker marker in CollectMarkers(player))
        {
            if (marker == null) continue;
            doc.nodes.Add(new ChartNode
            {
                beat = marker.beat,
                order = marker.order,
                action = marker.action,
                gravity = marker.gravity,
                auto = marker.auto,
                visible = marker.visible,
                strength = marker.strength,
                positionY = marker.transform.position.y,
                segmentTemplateId = marker.segmentTemplateId,
                segmentInstanceId = marker.segmentInstanceId,
                segmentTemplateNodeIndex = marker.segmentTemplateNodeIndex
            });
        }

        if (player.VfxEvents != null)
        {
            foreach (StageVfxEvent e in player.VfxEvents)
            {
                if (e == null) continue;
                doc.vfx.Add(new ChartVfxEvent
                {
                    beat = e.beat,
                    kind = e.kind,
                    durationBeats = e.durationBeats,
                    strength = e.strength,
                    frequency = e.frequency,
                    positionX = e.positionX,
                    positionY = e.positionY,
                    enterSeconds = e.enterSeconds,
                    leaveSeconds = e.leaveSeconds,
                    rotationAngle = e.rotationAngle,
                    counterClockwise = e.counterClockwise,
                    rotationDuration = e.rotationDuration,
                    segmentTemplateId = e.segmentTemplateId,
                    segmentInstanceId = e.segmentInstanceId,
                    segmentTemplateVfxIndex = e.segmentTemplateVfxIndex
                });
            }
        }

        if (player.SegmentTemplates != null)
        {
            foreach (SegmentTemplate template in player.SegmentTemplates)
            {
                if (template == null) continue;
                var chartTemplate = new ChartSegmentTemplate
                {
                    id = template.id,
                    name = template.name,
                    durationBeats = template.durationBeats
                };
                if (template.nodes != null)
                {
                    foreach (SegmentTemplateNode node in template.nodes)
                    {
                        if (node == null) continue;
                        chartTemplate.nodes.Add(new ChartSegmentNode
                        {
                            relativeBeat = node.relativeBeat,
                            action = node.action,
                            gravity = node.gravity,
                            auto = node.auto,
                            visible = node.visible,
                            strength = node.strength,
                            positionY = node.positionY
                        });
                    }
                }
                if (template.vfx != null)
                {
                    foreach (SegmentTemplateVfx vfx in template.vfx)
                    {
                        if (vfx == null) continue;
                        chartTemplate.vfx.Add(new ChartSegmentVfx
                        {
                            relativeBeat = vfx.relativeBeat,
                            kind = vfx.kind,
                            durationBeats = vfx.durationBeats,
                            strength = vfx.strength,
                            frequency = vfx.frequency,
                            positionX = vfx.positionX,
                            positionY = vfx.positionY,
                            enterSeconds = vfx.enterSeconds,
                            leaveSeconds = vfx.leaveSeconds,
                            rotationAngle = vfx.rotationAngle,
                            counterClockwise = vfx.counterClockwise,
                            rotationDuration = vfx.rotationDuration
                        });
                    }
                }
                doc.rhythmSegments.templates.Add(chartTemplate);
            }
        }

        if (player.RhythmSegments != null)
        {
            foreach (RhythmSegment segment in player.RhythmSegments)
            {
                if (segment == null) continue;
                doc.rhythmSegments.instances.Add(new ChartRhythmSegmentInstance
                {
                    templateId = segment.templateId,
                    instanceId = segment.instanceId,
                    startBeat = segment.startBeat
                });
            }
        }

        return doc;
    }

    // ---------- 导入：ChartDocument → 场景 ----------

    public static void ApplyDocument(ChartPlayer player, ChartDocument doc)
    {
        if (player == null || doc == null) return;

        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Import Chart JSON");
        Undo.RecordObject(player, "Import Chart JSON");

        ApplyBpm(player, doc);
        ReplaceNodes(player, doc);
        ApplyVfx(player, doc);
        ApplyRhythmSegments(player, doc);
        ApplyOffset(player, doc);
        player.ClearBakedData();
        player.UpdatePos(0f);

        Undo.CollapseUndoOperations(undoGroup);

        player.MarkDirty();
        EditorUtility.SetDirty(player);
        MarkSceneDirty(player);

        Debug.Log(
            $"[Chart] 已导入 {player.name}：" +
            $"{doc.nodes?.Count ?? 0} 节点 / {doc.bpm?.Count ?? 0} BPM 段 / " +
            $"{doc.vfx?.Count ?? 0} 视效 / " +
            $"{doc.rhythmSegments?.instances?.Count ?? 0} 节奏段实例。");
    }

    private static void ApplyBpm(ChartPlayer player, ChartDocument doc)
    {
        if (player.BpmTimeline == null) return;

        var segments = new List<BpmSegment>();
        if (doc.bpm != null)
        {
            foreach (ChartBpmSegment s in doc.bpm)
            {
                if (s == null) continue;
                segments.Add(new BpmSegment { beat = s.beat, bpm = s.bpm, speed = s.speed });
            }
        }

        if (segments.Count == 0)
        {
            segments.Add(new BpmSegment { beat = 0f, bpm = 120f, speed = 5f });
        }
        else if (segments[0].beat != 0f)
        {
            Debug.LogWarning("[Chart] BPM 首段 beat 不为 0，可能导致时间换算异常。", player);
        }

        player.BpmTimeline.segments = segments;
        player.BpmTimeline.RebuildDistanceCache();
    }

    private static void ReplaceNodes(ChartPlayer player, ChartDocument doc)
    {
        Transform root = ResolveRoot(player);

        NodeMarker[] existing = root.GetComponentsInChildren<NodeMarker>(false);
        foreach (NodeMarker marker in existing)
            if (marker != null)
                Undo.DestroyObjectImmediate(marker.gameObject);

        if (doc.nodes == null || doc.nodes.Count == 0)
            return;

        NodeMarker prefab = ResolveNodePrefab(player);
        if (prefab == null)
        {
            Debug.LogError($"[Chart] 无法加载 Node Prefab：{DefaultNodePrefabPath}", player);
            return;
        }

        var ordered = new List<ChartNode>(doc.nodes);
        ordered.Sort((a, b) =>
        {
            int byBeat = a.beat.CompareTo(b.beat);
            return byBeat != 0 ? byBeat : a.order.CompareTo(b.order);
        });

        NodeAppearanceSet appearance = player.ResolveNodeAppearanceSet();

        foreach (ChartNode node in ordered)
        {
            if (node == null) continue;

            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab.gameObject, root);
            Undo.RegisterCreatedObjectUndo(go, "Import Chart Node");

            NodeMarker marker = go.GetComponent<NodeMarker>();
            if (marker == null)
            {
                Undo.DestroyObjectImmediate(go);
                continue;
            }

            marker.beat = node.beat;
            marker.order = node.order;
            marker.action = node.action;
            marker.gravity = node.gravity;
            marker.auto = node.auto;
            marker.visible = node.visible;
            marker.strength = node.strength;
            marker.segmentTemplateId = node.segmentTemplateId;
            marker.segmentInstanceId = node.segmentInstanceId;
            marker.segmentTemplateNodeIndex = node.segmentTemplateNodeIndex;

            Vector3 position = root.position;
            position.y = node.positionY;
            marker.transform.position = position;

            marker.ApplyAppearance(appearance);
            marker.ApplyVisibility();

            PrefabUtility.RecordPrefabInstancePropertyModifications(go);
            PrefabUtility.RecordPrefabInstancePropertyModifications(marker);
            PrefabUtility.RecordPrefabInstancePropertyModifications(marker.transform);
            EditorUtility.SetDirty(marker);
        }
    }

    private static void ApplyVfx(ChartPlayer player, ChartDocument doc)
    {
        player.VfxEventsEditable.Clear();
        if (doc.vfx == null) return;

        foreach (ChartVfxEvent vfx in doc.vfx)
        {
            if (vfx == null) continue;
            player.VfxEventsEditable.Add(new StageVfxEvent
            {
                beat = vfx.beat,
                kind = vfx.kind,
                durationBeats = vfx.durationBeats,
                strength = vfx.strength,
                frequency = vfx.frequency,
                positionX = vfx.positionX,
                positionY = vfx.positionY,
                enterSeconds = vfx.enterSeconds,
                leaveSeconds = vfx.leaveSeconds,
                rotationAngle = vfx.rotationAngle,
                counterClockwise = vfx.counterClockwise,
                rotationDuration = vfx.rotationDuration,
                segmentTemplateId = vfx.segmentTemplateId,
                segmentInstanceId = vfx.segmentInstanceId,
                segmentTemplateVfxIndex = vfx.segmentTemplateVfxIndex
            });
        }
    }

    private static void ApplyRhythmSegments(ChartPlayer player, ChartDocument doc)
    {
        player.SegmentTemplatesEditable.Clear();
        player.RhythmSegmentsEditable.Clear();
        if (doc.rhythmSegments == null) return;

        if (doc.rhythmSegments.templates != null)
        {
            foreach (ChartSegmentTemplate template in doc.rhythmSegments.templates)
            {
                if (template == null) continue;
                var segmentTemplate = new SegmentTemplate
                {
                    id = template.id,
                    name = template.name,
                    durationBeats = template.durationBeats
                };
                if (template.nodes != null)
                {
                    foreach (ChartSegmentNode node in template.nodes)
                    {
                        if (node == null) continue;
                        segmentTemplate.nodes.Add(new SegmentTemplateNode
                        {
                            relativeBeat = node.relativeBeat,
                            action = node.action,
                            gravity = node.gravity,
                            auto = node.auto,
                            visible = node.visible,
                            strength = node.strength,
                            positionY = node.positionY
                        });
                    }
                }
                if (template.vfx != null)
                {
                    foreach (ChartSegmentVfx vfx in template.vfx)
                    {
                        if (vfx == null) continue;
                        segmentTemplate.vfx.Add(new SegmentTemplateVfx
                        {
                            relativeBeat = vfx.relativeBeat,
                            kind = vfx.kind,
                            durationBeats = vfx.durationBeats,
                            strength = vfx.strength,
                            frequency = vfx.frequency,
                            positionX = vfx.positionX,
                            positionY = vfx.positionY,
                            enterSeconds = vfx.enterSeconds,
                            leaveSeconds = vfx.leaveSeconds,
                            rotationAngle = vfx.rotationAngle,
                            counterClockwise = vfx.counterClockwise,
                            rotationDuration = vfx.rotationDuration
                        });
                    }
                }
                player.SegmentTemplatesEditable.Add(segmentTemplate);
            }
        }

        if (doc.rhythmSegments.instances != null)
        {
            foreach (ChartRhythmSegmentInstance instance in doc.rhythmSegments.instances)
            {
                if (instance == null) continue;
                player.RhythmSegmentsEditable.Add(new RhythmSegment
                {
                    templateId = instance.templateId,
                    instanceId = instance.instanceId,
                    startBeat = instance.startBeat
                });
            }
        }
    }

    private static void ApplyOffset(ChartPlayer player, ChartDocument doc)
    {
        if (doc.song == null) return;

        // 铺面偏移属于每个谱面，存回 ChartPlayer 组件本身。
        Undo.RecordObject(player, "Import Chart Offset");
        player.ChartOffsetMilliseconds = doc.song.chartOffsetMilliseconds;
        EditorUtility.SetDirty(player);
    }

    // ---------- 工具 ----------

    private static NodeMarker[] CollectMarkers(ChartPlayer player)
    {
        Transform root = ResolveRoot(player);
        NodeMarker[] markers = root.GetComponentsInChildren<NodeMarker>(false);
        System.Array.Sort(markers, (a, b) =>
        {
            int byBeat = a.beat.CompareTo(b.beat);
            return byBeat != 0 ? byBeat : a.order.CompareTo(b.order);
        });
        return markers;
    }

    private static Transform ResolveRoot(ChartPlayer player) =>
        player.scanRoot != null ? player.scanRoot : player.transform;

    private static NodeMarker ResolveNodePrefab(ChartPlayer player) =>
        player.nodePrefab != null
            ? player.nodePrefab
            : AssetDatabase.LoadAssetAtPath<NodeMarker>(DefaultNodePrefabPath);

    private static ChartPlayer ResolveSelected()
    {
        if (Selection.activeGameObject != null &&
            Selection.activeGameObject.TryGetComponent(out ChartPlayer player))
        {
            return player;
        }

        EditorUtility.DisplayDialog(
            "未找到 ChartPlayer",
            "请在 Hierarchy 中选中一个带有 ChartPlayer 组件的物体。",
            "确定");
        return null;
    }

    private static string BuildDocumentId(ChartPlayer player)
    {
        var scene = player.gameObject.scene;
        string id = scene.IsValid() && !string.IsNullOrEmpty(scene.name)
            ? scene.name
            : player.name;
        return string.IsNullOrEmpty(id) ? "Chart" : id;
    }

    private static string SanitizeFileName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "Chart" : name;
    }

    private static void MarkSceneDirty(ChartPlayer player)
    {
        var scene = player.gameObject.scene;
        if (scene.IsValid() && !string.IsNullOrEmpty(scene.path))
            EditorSceneManager.MarkSceneDirty(scene);
    }
}
