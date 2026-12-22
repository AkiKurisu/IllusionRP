using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Illusion.Rendering
{
    internal sealed partial class IllusionDebugPanels
    {
        public const string TimingsPanelName = "Illusion Timings";

        private const float TimingsRefreshRate = 1f / 5f;
        private const string FpsFormatString = "{0:F1}";
        private const string MsFormatString = "{0:F2}ms";

        private static readonly string[] FrameStatColumns = { "Avg", "Min", "Max" };
        private static readonly string[] PassTimingColumns = { "CPU", "GPU", "GPU Max" };

        private IllusionPassTimings _timings;

        private IEnumerable<DebugUI.Widget> CreateTimingWidgets()
        {
            _timings = new IllusionPassTimings();

            _resets.Add(() =>
            {
                _timings.AverageOverOneSecond = true;
                _timings.HideInactivePasses = true;
                _timings.ResetStats();
            });

            if (!SystemInfo.supportsGpuRecorder)
            {
                yield return new DebugUI.MessageBox
                {
                    displayName = "GPU pass timestamps are not supported on this graphics device.",
                    style = DebugUI.MessageBox.Style.Warning
                };
            }

            yield return Section("Options",
                new DebugUI.BoolField
                {
                    displayName = "Average Over 1s",
                    tooltip = "Average pass timings over a one-second window.",
                    getter = () => _timings.AverageOverOneSecond,
                    setter = value => _timings.AverageOverOneSecond = value
                },
                new DebugUI.BoolField
                {
                    displayName = "Hide Inactive Passes",
                    tooltip = "Hide passes that did not run in the recent sampling window.",
                    getter = () => _timings.HideInactivePasses,
                    setter = value => _timings.HideInactivePasses = value
                },
                new DebugUI.Button
                {
                    displayName = "Reset Peaks",
                    action = () => _timings.ResetStats()
                });

            yield return CreateFrameSummaryFoldout(_timings);

            var groups = _timings.Groups;
            for (int i = 0; i < groups.Length; i++)
                yield return CreatePassGroupFoldout(_timings, groups[i]);
        }

        private static DebugUI.Foldout CreateFrameSummaryFoldout(IllusionPassTimings timings)
        {
            var foldout = new DebugUI.Foldout
            {
                displayName = "Frame Summary",
                opened = true,
                columnLabels = FrameStatColumns
            };

            foldout.children.Add(
                CreateMetricRow("Frame Rate (FPS)", FpsFormatString, timings,
                    t => t.FpsStats.DisplayAvg, t => t.FpsStats.DisplayMin, t => t.FpsStats.DisplayMax),
                CreateMetricRow("Frame Time", MsFormatString, timings,
                    t => t.FrameTimeStats.DisplayAvg, t => t.FrameTimeStats.DisplayMin, t => t.FrameTimeStats.DisplayMax),
                CreateMetricRow("CPU Main Thread", MsFormatString, timings,
                    t => t.CpuMainThreadStats.DisplayAvg, t => t.CpuMainThreadStats.DisplayMin, t => t.CpuMainThreadStats.DisplayMax),
                CreateMetricRow("CPU Render Thread", MsFormatString, timings,
                    t => t.CpuRenderThreadStats.DisplayAvg, t => t.CpuRenderThreadStats.DisplayMin, t => t.CpuRenderThreadStats.DisplayMax),
#if !UNITY_EDITOR
                CreateMetricRow("GPU Frame", MsFormatString, timings,
                    t => t.GpuFrameStats.DisplayAvg, t => t.GpuFrameStats.DisplayMin, t => t.GpuFrameStats.DisplayMax),
#endif
                CreateMetricRow("Render Graph GPU", MsFormatString, timings,
                    t => t.RenderGraphGpuStats.DisplayAvg, t => t.RenderGraphGpuStats.DisplayMin, t => t.RenderGraphGpuStats.DisplayMax),
                CreateMetricRow("Tracked Passes GPU", MsFormatString, timings,
                    t => t.TrackedPassesGpuStats.DisplayAvg, t => t.TrackedPassesGpuStats.DisplayMin, t => t.TrackedPassesGpuStats.DisplayMax));

            return foldout;
        }

        private static DebugUI.ValueTuple CreateMetricRow(
            string displayName,
            string formatString,
            IllusionPassTimings timings,
            Func<IllusionPassTimings, float> avgGetter,
            Func<IllusionPassTimings, float> minGetter,
            Func<IllusionPassTimings, float> maxGetter)
        {
            return new DebugUI.ValueTuple
            {
                displayName = displayName,
                values = new[]
                {
                    new DebugUI.Value
                    {
                        refreshRate = TimingsRefreshRate,
                        formatString = formatString,
                        getter = () =>
                        {
                            timings.MarkPanelVisible();
                            return avgGetter(timings);
                        }
                    },
                    new DebugUI.Value
                    {
                        refreshRate = TimingsRefreshRate,
                        formatString = formatString,
                        getter = () =>
                        {
                            timings.MarkPanelVisible();
                            return minGetter(timings);
                        }
                    },
                    new DebugUI.Value
                    {
                        refreshRate = TimingsRefreshRate,
                        formatString = formatString,
                        getter = () =>
                        {
                            timings.MarkPanelVisible();
                            return maxGetter(timings);
                        }
                    }
                }
            };
        }

        private static DebugUI.Foldout CreatePassGroupFoldout(IllusionPassTimings timings, IllusionPassTimings.PassGroup group)
        {
            var foldout = new DebugUI.Foldout
            {
                displayName = group.DisplayName,
                opened = true,
                columnLabels = PassTimingColumns,
                isHiddenCallback = () => timings.IsGroupHidden(group)
            };

            for (int i = 0; i < group.Entries.Length; i++)
            {
                var entry = group.Entries[i];
                foldout.children.Add(new DebugUI.ValueTuple
                {
                    displayName = entry.DisplayName,
                    isHiddenCallback = () => timings.IsEntryHidden(entry),
                    values = new[]
                    {
                        new DebugUI.Value
                        {
                            refreshRate = TimingsRefreshRate,
                            formatString = MsFormatString,
                            getter = () => timings.GetCpuMs(entry)
                        },
                        new DebugUI.Value
                        {
                            refreshRate = TimingsRefreshRate,
                            formatString = MsFormatString,
                            getter = () => timings.GetGpuMs(entry)
                        },
                        new DebugUI.Value
                        {
                            refreshRate = TimingsRefreshRate,
                            formatString = MsFormatString,
                            getter = () => timings.GetGpuMaxMs(entry)
                        }
                    }
                });
            }

            return foldout;
        }
    }
}
