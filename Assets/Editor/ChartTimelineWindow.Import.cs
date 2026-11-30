using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public partial class ChartTimelineWindow
{
    /// <summary>导入 CSV 作为预览参考节拍（每行 beat 与 0/1 两个数字；替换旧预览，不写入谱面）。</summary>
    private void ImportBeatsFromCsv()
    {
        if (targetPlayer == null) return;
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog(
                "无法导入",
                "请在退出 Play 模式后再导入 CSV。",
                "确定");
            return;
        }

        string path = EditorUtility.OpenFilePanel("导入 Beat CSV（预览参考）", string.Empty, "csv");
        if (string.IsNullOrEmpty(path)) return;

        if (!TryReadBeatCsv(path, out List<PreviewBeatEntry> beats, out string error))
        {
            EditorUtility.DisplayDialog("CSV 导入失败", error, "确定");
            return;
        }

        if (previewBeats == null)
            previewBeats = new List<PreviewBeatEntry>();
        else
            previewBeats.Clear();
        previewBeats.AddRange(beats);
        InvalidatePreviewBeatCache();
        scheduledPreviewClickBeat = float.NegativeInfinity;

        Debug.Log(
            $"Chart Timeline: 已从 CSV 导入 {beats.Count} 个参考 beat（预览栏，不写入谱面）：" +
            $"{Path.GetFileName(path)}");
        ShowNotification(new GUIContent($"已导入 {beats.Count} 个参考 beat"));
        RequestRepaint();
    }

    private static bool TryReadBeatCsv(
        string path,
        out List<PreviewBeatEntry> beats,
        out string error)
    {
        beats = new List<PreviewBeatEntry>();
        error = string.Empty;

        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(
                stream,
                Encoding.UTF8,
                detectEncodingFromByteOrderMarks: true);

            int lineNumber = 0;
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                lineNumber++;
                string value = line.Trim();
                if (value.Length == 0) continue;

                if (value.Length >= 2 &&
                    value[0] == '"' &&
                    value[value.Length - 1] == '"')
                {
                    value = value.Substring(1, value.Length - 2).Trim();
                }

                string[] parts = value.Split(
                    new[] { ',', '\t', ' ' },
                    StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 2)
                {
                    error = $"第 {lineNumber} 行需要两个数字（beat 和 0/1）：{value}";
                    return false;
                }

                if (!TryParseFloat(parts[0], out float beat))
                {
                    error = $"第 {lineNumber} 行的 beat 不是有效数字：{parts[0]}";
                    return false;
                }
                if (float.IsNaN(beat) || float.IsInfinity(beat))
                {
                    error = $"第 {lineNumber} 行的 beat 不是有限数字：{parts[0]}";
                    return false;
                }
                if (beat < 0f)
                {
                    error = $"第 {lineNumber} 行的 beat 不能为负数：{parts[0]}";
                    return false;
                }

                if (!TryParseFloat(parts[1], out float flagValue) ||
                    (flagValue != 0f && flagValue != 1f))
                {
                    error = $"第 {lineNumber} 行的第二个数字必须是 0 或 1：{parts[1]}";
                    return false;
                }

                beats.Add(new PreviewBeatEntry
                {
                    beat = beat,
                    flag = flagValue > 0f ? 1 : 0
                });
            }
        }
        catch (Exception exception)
        {
            error = $"无法读取文件：\n{exception.Message}";
            return false;
        }

        if (beats.Count == 0)
        {
            error = "CSV 中没有可导入的数据。每行填写 beat 和 0/1 两个数字，空行会被忽略。";
            return false;
        }

        return true;
    }

    private static bool TryParseFloat(string text, out float value)
    {
        return float.TryParse(
                   text,
                   NumberStyles.Float,
                   CultureInfo.InvariantCulture,
                   out value) ||
               float.TryParse(
                   text,
                   NumberStyles.Float,
                   CultureInfo.CurrentCulture,
                   out value);
    }
}
