using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

public partial class ChartTimelineWindow
{
    private const float DuplicateBeatEpsilon = 0.0001f;

    private NodeMarker rangeSelectionAnchor;

    private void RequestRepaint()
    {
        if (windowVisible)
            Repaint();
        if (showCameraFraming)
            SceneView.RepaintAll();
    }

    /// <summary>仅失效节点缓存与完美路线预览缓存（不重扫舞台动画事件）。</summary>
    private void InvalidateMarkers()
    {
        markersDirty = true;
        editorPerfectRouteDirty = true;
        RequestRepaint();
        SceneView.RepaintAll();
    }

    /// <summary>仅失效舞台动画事件缓存（动画组件字段变化时使用）。</summary>
    private void InvalidateAnimationEvents()
    {
        animationEventsDirty = true;
        editorPerfectRouteDirty = true; // 飞入飞出会改变碰撞在场，进而影响轨迹预览
        RequestRepaint();
        SceneView.RepaintAll();
    }

    /// <summary>全量失效（层级变化 / Undo / PlayMode 等无法判定范围时使用）。</summary>
    private void InvalidateMarkerCache()
    {
        markersDirty = true;
        animationEventsDirty = true;
        editorPerfectRouteDirty = true;
        RequestRepaint();
        SceneView.RepaintAll();
    }

    private NodeMarker[] GetMarkers()
    {
        if (targetPlayer == null)
            return System.Array.Empty<NodeMarker>();

        targetPlayer.EnsureNodeDataMigrated();

        Transform root = targetPlayer.scanRoot != null ? targetPlayer.scanRoot : targetPlayer.transform;
        if (root != cachedMarkerRoot)
        {
            cachedMarkerRoot = root;
            markersDirty = true;
        }

        if (!markersDirty)
            return cachedMarkers;

        cachedMarkers = root.GetComponentsInChildren<NodeMarker>(false);
        System.Array.Sort(cachedMarkers, (a, b) =>
        {
            int byBeat = a.beat.CompareTo(b.beat);
            return byBeat != 0 ? byBeat : a.order.CompareTo(b.order);
        });
        markersDirty = false;

        var validMarkers = new HashSet<NodeMarker>(cachedMarkers);
        int previousCount = selection.Count;
        selection.RemoveAll(m => m == null || !validMarkers.Contains(m));
        RebuildSelectionLookup();
        if (selection.Count != previousCount)
            SyncSelectionToUnity();

        return cachedMarkers;
    }

    private bool IsSelected(NodeMarker marker) => selectionLookup.Contains(marker);

    private void AddToSelection(NodeMarker marker)
    {
        if (marker == null || !selectionLookup.Add(marker)) return;
        selection.Add(marker);
    }

    private void RemoveFromSelection(NodeMarker marker)
    {
        if (marker == null || !selectionLookup.Remove(marker)) return;
        selection.Remove(marker);
    }

    private void ClearSelection()
    {
        selection.Clear();
        selectionLookup.Clear();
    }

    /// <summary>
    /// 节点成为当前选中后调用，清空节奏段 / BPM / 屏幕震动等其他轨道的选中态，
    /// 避免按下 Delete 时优先级误判（例如删不掉节点、反而删掉其他轨道）。
    /// </summary>
    private void ClearNonNodeSelections()
    {
        selectedSegmentIndex = -1;
        selectedBpmSegmentIndex = -1;
        selectedVfxIndex = -1;
    }

    private void ReplaceSelection(IEnumerable<NodeMarker> markers)
    {
        ClearSelection();
        foreach (NodeMarker marker in markers)
            AddToSelection(marker);
    }

    private void RebuildSelectionLookup()
    {
        selectionLookup.Clear();
        foreach (NodeMarker marker in selection)
            if (marker != null) selectionLookup.Add(marker);
    }

    private void OnHierarchyChanged() => InvalidateMarkerCache();

    private void OnUndoRedoPerformed() => InvalidateMarkerCache();

    private void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        InvalidateMarkerCache();

        if (state == PlayModeStateChange.ExitingEditMode)
        {
            if (targetPlayer != null &&
                targetPlayer.BpmTimeline != null)
            {
                ChartPlayer.SetEditorPlayStartBeat(
                    targetPlayer,
                    playStartBeat);
            }
        }
        else if (state == PlayModeStateChange.EnteredEditMode)
        {
            SelectChartOwnerAfterPlayMode();
        }
    }

    private void SelectChartOwnerAfterPlayMode()
    {
        ChartPlayer[] players = Object.FindObjectsByType<ChartPlayer>(
            FindObjectsSortMode.None);
        if (players.Length != 1)
        {
            Debug.LogWarning(
                $"退出 Play Mode 后找到 {players.Length} 个 ChartPlayer，无法确定 Chart 拥有者。");
            return;
        }

        targetPlayer = players[0];
        Selection.activeGameObject = players[0].gameObject;
    }

    private UndoPropertyModification[] OnPostprocessModifications(
        UndoPropertyModification[] modifications)
    {
        foreach (UndoPropertyModification modification in modifications)
        {
            Object target = modification.currentValue.target;
            if (target is NodeMarker ||
                target == targetPlayer)
            {
                InvalidateMarkers();
                if (targetPlayer != null)
                {
                    if (target is NodeMarker || target == targetPlayer)
                    {
                        targetPlayer.MarkDirty();
                    }

                    targetPlayer.QueueUpdatePos(
                        target is NodeMarker marker ? marker.beat : 0f);
                }
                break;
            }
        }
        return modifications;
    }

    private void SelectAllNodes()
    {
        if (targetPlayer == null) return;

        ReplaceSelection(GetMarkers());
        ClearNonNodeSelections();
        SyncSelectionToUnity();
        RequestRepaint();
        SceneView.RepaintAll();
    }

    private void SelectRangeTo(NodeMarker target, NodeMarker[] markers)
    {
        int targetIndex = System.Array.IndexOf(markers, target);
        if (targetIndex < 0)
            return;

        NodeMarker anchor = ResolveRangeSelectionAnchor(markers);
        if (anchor == null)
        {
            rangeSelectionAnchor = target;
            ReplaceSelection(new[] { target });
            return;
        }

        int anchorIndex = System.Array.IndexOf(markers, anchor);
        if (anchorIndex < 0)
        {
            rangeSelectionAnchor = target;
            ReplaceSelection(new[] { target });
            return;
        }

        int firstIndex = Mathf.Min(anchorIndex, targetIndex);
        int lastIndex = Mathf.Max(anchorIndex, targetIndex);
        ClearSelection();
        for (int i = firstIndex; i <= lastIndex; i++)
            AddToSelection(markers[i]);
        rangeSelectionAnchor = anchor;
    }

    private NodeMarker ResolveRangeSelectionAnchor(NodeMarker[] markers)
    {
        if (rangeSelectionAnchor != null &&
            selectionLookup.Contains(rangeSelectionAnchor) &&
            System.Array.IndexOf(markers, rangeSelectionAnchor) >= 0)
        {
            return rangeSelectionAnchor;
        }

        foreach (NodeMarker marker in selection)
        {
            if (marker != null &&
                System.Array.IndexOf(markers, marker) >= 0)
            {
                return marker;
            }
        }

        return null;
    }

    private void CreateNodeAtPlayhead()
    {
        if (targetPlayer == null) return;

        float beat = Mathf.Max(0f, playheadBeat);
        if (snap > 0f)
            beat = Mathf.Round(beat / snap) * snap;

        CreateNodeAtBeat(beat, GetMarkers(), true);
    }

    private void CreateNodeAtBeat(float beat, NodeMarker[] markers, bool inheritPreviousType)
    {
        targetPlayer.EnsureNodeDataMigrated();

        NodeMarker occupiedMarker = FindMarkerAtBeat(beat, markers, false);
        if (occupiedMarker != null)
        {
            ShowDuplicateBeatNotification(beat);
            return;
        }

        Transform root = targetPlayer.scanRoot != null ? targetPlayer.scanRoot : targetPlayer.transform;
        NodeMarker previous = null;
        foreach (NodeMarker candidate in markers)
        {
            if (candidate == null) continue;
            if (candidate.beat > beat) break;
            previous = candidate;
        }

        if (nodePrefab == null)
            nodePrefab = AssetDatabase.LoadAssetAtPath<NodeMarker>(NodePrefabPath);
        if (nodePrefab == null)
        {
            Debug.LogError($"Chart Timeline 无法加载 Node Prefab：{NodePrefabPath}");
            return;
        }

        var go = (GameObject)PrefabUtility.InstantiatePrefab(nodePrefab.gameObject, root);
        Undo.RegisterCreatedObjectUndo(go, "Create Node Marker");

        var marker = go.GetComponent<NodeMarker>();
        marker.beat = beat;
        marker.order = 0;
        marker.action = inheritPreviousType && previous != null
            ? previous.action
            : nodePrefab.action;
        marker.gravity = inheritPreviousType && previous != null
            ? previous.gravity
            : nodePrefab.gravity;
        marker.auto = inheritPreviousType && previous != null
            ? previous.auto
            : nodePrefab.auto;
        marker.visible = inheritPreviousType && previous != null
            ? previous.visible
            : nodePrefab.visible;
        marker.strength = inheritPreviousType && previous != null
            ? previous.strength
            : nodePrefab.strength;
        marker.ApplyAppearance(targetPlayer.ResolveNodeAppearanceSet());
        marker.ApplyVisibility();

        Vector3 position = previous != null ? previous.transform.position : root.position;
        position.x = root.position.x;
        marker.transform.position = position;

        targetPlayer.UpdatePos(beat);
        PrefabUtility.RecordPrefabInstancePropertyModifications(go);
        PrefabUtility.RecordPrefabInstancePropertyModifications(marker);
        PrefabUtility.RecordPrefabInstancePropertyModifications(marker.transform);

        targetPlayer.MarkDirty();
        EditorUtility.SetDirty(targetPlayer);
        Selection.activeGameObject = go;
        InvalidateMarkers();
    }

    private NodeMarker FindMarkerAtBeat(
        float beat,
        NodeMarker[] markers,
        bool ignoreSelected)
    {
        foreach (NodeMarker marker in markers)
        {
            if (marker == null || (ignoreSelected && IsSelected(marker)))
                continue;
            if (Mathf.Abs(marker.beat - beat) <= DuplicateBeatEpsilon)
                return marker;
        }

        return null;
    }

    private void ShowDuplicateBeatNotification(float beat)
    {
        ShowNotification(
            new GUIContent($"Beat {beat:0.###} 已有节点，不能双压"));
    }

    private void DeleteSelection()
    {
        if (targetPlayer == null || selection.Count == 0) return;

        NodeMarker[] selectedNodes = selection.Where(m => m != null).ToArray();
        if (selectedNodes.Length == 0) return;

        // 在销毁前收集被删除的「生成节点」信息，用于同步模板。
        var deletions = new List<SegmentNodeDeletion>();
        foreach (NodeMarker marker in selectedNodes)
        {
            if (marker != null &&
                !string.IsNullOrEmpty(marker.segmentTemplateId) &&
                marker.segmentTemplateNodeIndex >= 0)
            {
                deletions.Add(new SegmentNodeDeletion(
                    marker.segmentTemplateId,
                    marker.segmentTemplateNodeIndex));
            }
        }

        ClearSelection();
        SyncSelectionToUnity();

        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName($"Delete {selectedNodes.Length} Nodes");
        foreach (NodeMarker marker in selectedNodes)
            Undo.DestroyObjectImmediate(marker.gameObject);
        Undo.CollapseUndoOperations(undoGroup);

        if (deletions.Count > 0)
            HandleDeletedSegmentNodes(deletions);

        targetPlayer.MarkDirty();
        InvalidateMarkers();
        RequestRepaint();
    }

    private void CopySelection()
    {
        if (selection.Count == 0)
            return;

        if (clipboardNodes == null)
            clipboardNodes = new List<NodeClipboardEntry>();
        clipboardNodes.Clear();

        foreach (NodeMarker marker in selection)
        {
            if (marker == null)
                continue;

            clipboardNodes.Add(new NodeClipboardEntry
            {
                beat = marker.beat,
                order = marker.order,
                action = marker.action,
                gravity = marker.gravity,
                auto = marker.auto,
                visible = marker.visible,
                strength = marker.strength,
                positionY = marker.transform.position.y
            });
        }

        if (clipboardNodes.Count == 0)
            return;

        clipboardNodes.Sort((a, b) =>
        {
            int byBeat = a.beat.CompareTo(b.beat);
            return byBeat != 0 ? byBeat : a.order.CompareTo(b.order);
        });

        ShowNotification(new GUIContent($"已复制 {clipboardNodes.Count} 个节点"));
    }

    private void PasteSelection()
    {
        if (targetPlayer == null ||
            clipboardNodes == null ||
            clipboardNodes.Count == 0)
        {
            return;
        }

        NodeMarker[] markers = GetMarkers();

        float anchorBeat = Mathf.Max(0f, playheadBeat);
        float minBeat = clipboardNodes[0].beat;
        float offset = anchorBeat - minBeat;

        float earliestTargetBeat = float.MaxValue;
        foreach (NodeClipboardEntry entry in clipboardNodes)
        {
            float targetBeat = Mathf.Max(0f, entry.beat + offset);
            if (FindMarkerAtBeat(targetBeat, markers, false) != null)
            {
                ShowNotification(new GUIContent("粘贴位置与已有节点冲突，已取消"));
                return;
            }
            earliestTargetBeat = Mathf.Min(earliestTargetBeat, targetBeat);
        }

        if (nodePrefab == null)
            nodePrefab = AssetDatabase.LoadAssetAtPath<NodeMarker>(NodePrefabPath);
        if (nodePrefab == null)
        {
            Debug.LogError($"Chart Timeline 无法加载 Node Prefab：{NodePrefabPath}");
            return;
        }

        Transform root = targetPlayer.scanRoot != null
            ? targetPlayer.scanRoot
            : targetPlayer.transform;
        NodeAppearanceSet appearanceSet = targetPlayer.ResolveNodeAppearanceSet();

        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName($"Paste {clipboardNodes.Count} Nodes");

        var created = new List<NodeMarker>(clipboardNodes.Count);
        foreach (NodeClipboardEntry entry in clipboardNodes)
        {
            float targetBeat = Mathf.Max(0f, entry.beat + offset);

            var go = (GameObject)PrefabUtility.InstantiatePrefab(nodePrefab.gameObject, root);
            Undo.RegisterCreatedObjectUndo(go, "Paste Node");

            var marker = go.GetComponent<NodeMarker>();
            marker.beat = targetBeat;
            marker.order = entry.order;
            marker.action = entry.action;
            marker.gravity = entry.gravity;
            marker.auto = entry.auto;
            marker.visible = entry.visible;
            marker.strength = entry.strength;
            marker.ApplyAppearance(appearanceSet);
            marker.ApplyVisibility();

            Vector3 position = root.position;
            position.x = root.position.x;
            position.y = entry.positionY;
            marker.transform.position = position;

            PrefabUtility.RecordPrefabInstancePropertyModifications(go);
            PrefabUtility.RecordPrefabInstancePropertyModifications(marker);
            PrefabUtility.RecordPrefabInstancePropertyModifications(marker.transform);

            created.Add(marker);
        }

        Undo.CollapseUndoOperations(undoGroup);

        targetPlayer.UpdatePos(earliestTargetBeat);
        targetPlayer.MarkDirty();
        EditorUtility.SetDirty(targetPlayer);
        InvalidateMarkers();

        ReplaceSelection(created);
        SyncSelectionToUnity();
        if (created.Count > 0)
            Selection.activeGameObject = created[0].gameObject;

        RequestRepaint();
        SceneView.RepaintAll();
    }

    private void AdjustOrder(int delta)
    {
        if (targetPlayer == null || selection.Count == 0) return;
        Undo.RegisterCompleteObjectUndo(selection.Cast<Object>().ToArray(), "Adjust Order");
        foreach (var m in selection)
        {
            if (m == null) continue;
            m.order += delta;
            EditorUtility.SetDirty(m);
        }
        targetPlayer.MarkDirty();
        InvalidateMarkers();
        RequestRepaint();
    }

    private void SyncSelectionToUnity()
    {
        var gameObjects = selection
            .Where(m => m != null)
            .Select(m => (Object)m.gameObject)
            .ToArray();
        var unitySelection = new HashSet<Object>(Selection.objects);
        if (gameObjects.Length == unitySelection.Count &&
            gameObjects.All(unitySelection.Contains))
        {
            return;
        }

        Selection.objects = gameObjects;
    }

    private void OnSelectionChange()
    {
        if (targetPlayer == null) return;

        Transform root = targetPlayer.scanRoot != null ? targetPlayer.scanRoot : targetPlayer.transform;
        var newSelection = GetSelectedNodeMarkers()
            .Where(m => m != null && m.transform.IsChildOf(root))
            .Distinct()
            .ToList();
        if (!selectionLookup.SetEquals(newSelection))
            ReplaceSelection(newSelection);

        if (newSelection.Count > 0)
        {
            ClearNonNodeSelections();
            float minBeat = newSelection.Min(m => m.beat);
            float viewBeats = Mathf.Max(1f, position.width) / pixelsPerBeat;
            if (minBeat < scrollBeat || minBeat > scrollBeat + viewBeats * 0.8f)
                scrollBeat = Mathf.Max(
                    MinScrollBeat,
                    minBeat - viewBeats * 0.2f);
        }

        // 场景选中 → 场景动画多选高亮（与 Node 一致）。
        SyncAnimationSelectionFromUnity();

        RequestRepaint();
        SceneView.RepaintAll();
    }

    private static IEnumerable<NodeMarker> GetSelectedNodeMarkers()
    {
        foreach (Object selected in Selection.objects)
        {
            if (selected is GameObject gameObject)
            {
                foreach (NodeMarker marker in
                         gameObject.GetComponentsInChildren<NodeMarker>(true))
                {
                    yield return marker;
                }
            }
            else if (selected is NodeMarker directlySelectedMarker)
            {
                yield return directlySelectedMarker;
            }
        }
    }
}
