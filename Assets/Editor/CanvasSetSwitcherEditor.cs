using UnityEditor;
using UnityEngine;

/// <summary>
/// CanvasSetSwitcher 的 Inspector 扩展：在 Inspector 底部为每个 Set 生成一个按钮，
/// 点击即可把 Clock 摆到该 Set 的位置与缩放（编辑模式定位用）。
/// </summary>
[CustomEditor(typeof(CanvasSetSwitcher))]
public sealed class CanvasSetSwitcherEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        CanvasSetSwitcher switcher = (CanvasSetSwitcher)target;
        CanvasSet[] sets = switcher.Sets;

        if (sets == null || sets.Length == 0)
            return;

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Editor: 把 Clock 摆到某个 Set", EditorStyles.boldLabel);

        for (int i = 0; i < sets.Length; i++)
        {
            string label = sets[i] != null && !string.IsNullOrEmpty(sets[i].name)
                ? $"To Set {i}（{sets[i].name}）"
                : $"To Set {i}";

            if (GUILayout.Button(label))
                ApplyClockToSet(i);
        }
    }

    private void ApplyClockToSet(int index)
    {
        CanvasSetSwitcher switcher = (CanvasSetSwitcher)target;
        RectTransform clock = switcher.Clock;
        if (clock == null)
        {
            Debug.LogWarning("CanvasSetSwitcher 未配置 Clock，无法应用。", switcher);
            return;
        }

        Undo.RecordObject(clock, "CanvasSetSwitcher To Set");
        switcher.ToSet(index);
        EditorUtility.SetDirty(clock);
    }
}
