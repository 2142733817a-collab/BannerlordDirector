using System;

namespace BannerlordAnimationRender
{
    // Pure text composition allows refusal content to be checked without showing UI.
    internal static class RecordingRefusalText
    {
        internal static string Build(string reason, string instruction, bool previewFallback)
        {
            string detail = string.IsNullOrWhiteSpace(reason) ? "原生检查未提供详细原因。" : reason;
            string outcome = previewFallback
                ? "本次将以预览运行，不会录制场景缓存。"
                : "任务未启动，当前编辑器保持不变。";
            return "动画录制未启动" + Environment.NewLine + Environment.NewLine
                + "检查原因：" + detail + Environment.NewLine + Environment.NewLine
                + instruction + Environment.NewLine + Environment.NewLine + outcome;
        }
    }
}
