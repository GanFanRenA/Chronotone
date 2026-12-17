using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(ChartPlayer))]
public class ChartPlayerEditor : Editor
{
    private SerializedProperty clipProperty;
    private SerializedProperty bpmTimelineProperty;
    private SerializedProperty bakedDataProperty;
    private SerializedProperty scanRootProperty;
    private SerializedProperty nodePrefabProperty;
    private SerializedProperty nodeAppearanceSetProperty;
    private SerializedProperty noBakePlaytestProperty;

    private void OnEnable()
    {
        clipProperty = serializedObject.FindProperty("clip");
        bpmTimelineProperty = serializedObject.FindProperty("bpmTimeline");
        bakedDataProperty = serializedObject.FindProperty("bakedData");
        scanRootProperty = serializedObject.FindProperty("scanRoot");
        nodePrefabProperty = serializedObject.FindProperty("nodePrefab");
        nodeAppearanceSetProperty =
            serializedObject.FindProperty("nodeAppearanceSet");
        noBakePlaytestProperty =
            serializedObject.FindProperty("noBakePlaytest");
    }

    public override void OnInspectorGUI()
    {
        ChartPlayer p = (ChartPlayer)target;
        if (p == null)
            return;

        serializedObject.Update();

        EditorGUILayout.LabelField("Stage（关卡元数据）", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(clipProperty);
        EditorGUILayout.PropertyField(bpmTimelineProperty, true);

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField(
            "Baked（烘焙产物，运行只读）",
            EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(bakedDataProperty);

        BakedStageData data = p.BakedData;
        if (data != null && p.HasBakedTrack)
        {
            EditorGUILayout.HelpBox(
                $"已烘焙：{data.NodeCount} 个节点，" +
                $"{data.SampleCount} 个轨道样本。\n" +
                "运行阶段直接读取该资产，不会重新烘焙。",
                MessageType.Info);
        }
        else if (data == null && p.HasLegacyBakedData)
        {
            EditorGUILayout.HelpBox(
                $"旧版内联烘焙数据：{p.Nodes.Count} 个节点。\n" +
                "内联数组会被 Unity 拆成逐元素覆盖写进场景，" +
                "上万条采样会让场景打开极慢。建议迁移到独立资产。",
                MessageType.Warning);
        }
        else
        {
            EditorGUILayout.HelpBox(
                "尚未烘焙。进入 Play 前请点击下方 “Bake Stage”。",
                MessageType.Warning);
        }

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField(
            "Playtest（免烘焙试玩）",
            EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(noBakePlaytestProperty);
        if (p.NoBakePlaytest)
        {
            EditorGUILayout.HelpBox(
                "进入 Play 时用当前场景的 NodeMarker 在内存里重建完美轨道，" +
                "不写资产、不需要保存场景；轨道被阻挡或未完成时也会尽量跟随。\n" +
                "需要场景里有 Player（PhysicsActionMode + BoxCollider2D）。" +
                "自动模式由 GameSettings 的 Auto Mode 控制。",
                MessageType.Info);
        }

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("Scan & Appearance", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(scanRootProperty);
        EditorGUILayout.PropertyField(nodePrefabProperty);
        EditorGUILayout.PropertyField(nodeAppearanceSetProperty);

        serializedObject.ApplyModifiedProperties();

        if (data == null && p.HasLegacyBakedData)
        {
            if (GUILayout.Button("迁移旧烘焙数据到独立资产"))
                p.MigrateLegacyBakedData();
        }

        EditorGUILayout.Space(6);
        using (new EditorGUI.DisabledScope(Application.isPlaying))
        {
            if (GUILayout.Button("Bake Stage"))
                p.Bake();
        }
    }
}
