using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public partial class ChartTimelineWindow
{
    /// <summary>
    /// 把预览参考节拍写入铺面（生成最基础的 NodeMarker）。仅在原铺面没有任何 Node 时允许，
    /// 否则弹窗提示并取消。写入后预览栏保留（黄蓝刻度仍作参考）。
    /// </summary>
    private void OverwriteChartFromPreview()
    {
        if (targetPlayer == null) return;
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog(
                "无法覆盖",
                "请在退出 Play 模式后再覆盖铺面。",
                "确定");
            return;
        }
        if (!HasPreviewBeats)
        {
            ShowNotification(new GUIContent("预览栏没有可覆盖的节拍"));
            return;
        }

        targetPlayer.EnsureNodeDataMigrated();

        Transform root = targetPlayer.scanRoot != null
            ? targetPlayer.scanRoot
            : targetPlayer.transform;
        NodeMarker[] existing = root.GetComponentsInChildren<NodeMarker>(false);
        if (existing != null && existing.Length > 0)
        {
            EditorUtility.DisplayDialog(
                "无法覆盖",
                "原铺面已有 Node，无法覆盖。\n请先清空铺面节点再执行覆盖。",
                "确定");
            return;
        }

        if (nodePrefab == null)
            nodePrefab = AssetDatabase.LoadAssetAtPath<NodeMarker>(NodePrefabPath);
        if (nodePrefab == null)
        {
            EditorUtility.DisplayDialog(
                "无法覆盖",
                $"无法加载 Node Prefab：{NodePrefabPath}",
                "确定");
            return;
        }

        List<PreviewBeatEntry> sorted = GetSortedPreviewBeats();
        NodeAppearanceSet appearanceSet = targetPlayer.ResolveNodeAppearanceSet();

        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName($"Overwrite Chart From Preview ({sorted.Count} Nodes)");

        var created = new List<NodeMarker>(sorted.Count);
        var orderByBeat = new Dictionary<float, int>();
        foreach (PreviewBeatEntry entry in sorted)
        {
            float beat = Mathf.Max(0f, entry.beat + previewBeatOffset);

            GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(
                nodePrefab.gameObject,
                root);
            if (go == null)
            {
                Debug.LogError($"Chart Timeline 无法实例化 Node Prefab：{nodePrefab.name}");
                break;
            }

            Undo.RegisterCreatedObjectUndo(go, "Overwrite From Preview");

            NodeMarker marker = go.GetComponent<NodeMarker>();
            marker.beat = beat;
            orderByBeat.TryGetValue(beat, out int order);
            marker.order = order;
            orderByBeat[beat] = order + 1;

            // 最基础节点：无动作、无重力，忽略预览的 flag（黄蓝仅用于预览显示）。
            marker.action = NodeAction.None;
            marker.gravity = NodeGravity.None;
            marker.auto = false;
            marker.visible = true;
            marker.strength = 0f;

            marker.ApplyAppearance(appearanceSet);
            marker.ApplyVisibility();

            Vector3 position = root.position;
            position.x = root.position.x;
            marker.transform.position = position;

            PrefabUtility.RecordPrefabInstancePropertyModifications(go);
            PrefabUtility.RecordPrefabInstancePropertyModifications(marker);
            PrefabUtility.RecordPrefabInstancePropertyModifications(marker.transform);
            EditorUtility.SetDirty(marker);

            created.Add(marker);
        }

        Undo.CollapseUndoOperations(undoGroup);

        if (created.Count > 0)
            targetPlayer.UpdatePos(created[0].beat);

        targetPlayer.MarkDirty();
        EditorUtility.SetDirty(targetPlayer);
        InvalidateMarkers();

        ReplaceSelection(created);
        SyncSelectionToUnity();
        if (created.Count > 0)
            Selection.activeGameObject = created[0].gameObject;

        SceneView.RepaintAll();
        RequestRepaint();

        Debug.Log($"Chart Timeline: 已从预览覆盖铺面，创建 {created.Count} 个节点（预览栏保留）。");
        ShowNotification(new GUIContent($"已覆盖 {created.Count} 个节点"));
    }
}
