using System.IO;
using UnityEditor;
using UnityEngine;
using WarehouseMetrics;

public static class MetricsSampleMenu
{
    [MenuItem("Warehouse/Write Sample Metrics Log")]
    public static void WriteSample()
    {
        string rawDir = Path.GetFullPath(Path.Combine(Application.dataPath, "../MetricsLogs/sample"));
        string cleanDir = Path.GetFullPath(Path.Combine(Application.dataPath, "../MetricsLogs/clean"));
        string rawPath = SampleMetricsLogGenerator.WriteSampleLog(rawDir);
        MetricsCsvResult result = MetricsCsvProcessor.ProcessFile(rawPath, cleanDir);
        if (!result.Success)
        {
            Debug.LogError(string.Join("\n", result.Errors.ToArray()));
            return;
        }

        Debug.Log("Sample metrics log validated -> " + result.OutputPath);
        EditorUtility.RevealInFinder(result.OutputPath);
    }
}
