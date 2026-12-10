using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using WarehouseMetrics;

// Live writer for the metrics contract. One play session is one run.
// Raw CSV is kept. A clean copy is written only if validation passes.
public class MetricsRunLogger : MonoBehaviour
{
    public string runId = "run";
    public int seed;
    public string allocator = "nearest";
    public string planner = "astar_aipath";
    public int fleetSize = 1;

    readonly List<Dictionary<string, string>> rows = new List<Dictionary<string, string>>();
    bool flushed;

    public string RawDirectory
    {
        get { return Path.GetFullPath(Path.Combine(Application.dataPath, "../MetricsLogs/raw")); }
    }

    public string CleanDirectory
    {
        get { return Path.GetFullPath(Path.Combine(Application.dataPath, "../MetricsLogs/clean")); }
    }

    public void Log(int tick, string robotId, string taskId, string eventType, int cellX, int cellY, string detail)
    {
        // Contract: cell_x / cell_y are >= -1 (-1 = no cell). Out-of-grid values are clamped
        // and flagged in detail so the data problem stays visible instead of failing validation.
        bool outOfGrid = cellX < -1 || cellY < -1;
        if (cellX < -1) cellX = -1;
        if (cellY < -1) cellY = -1;
        if (outOfGrid) detail = string.IsNullOrEmpty(detail) ? "out_of_grid" : detail + " out_of_grid";

        var row = new Dictionary<string, string>();
        row["tick"] = tick.ToString();
        row["robot_id"] = robotId ?? "";
        row["task_id"] = taskId ?? "";
        row["event_type"] = eventType ?? "";
        row["cell_x"] = cellX.ToString();
        row["cell_y"] = cellY.ToString();
        row["run_id"] = runId;
        row["seed"] = seed.ToString();
        row["allocator"] = allocator;
        row["planner"] = planner;
        row["fleet_size"] = fleetSize.ToString();
        row["detail"] = detail ?? "";
        rows.Add(row);
    }

    public void Flush()
    {
        if (flushed || rows.Count == 0) return;
        flushed = true;

        Directory.CreateDirectory(RawDirectory);
        string rawPath = Path.Combine(RawDirectory, runId + ".csv");
        MetricsCsvProcessor.WriteCsv(rawPath, rows);

        MetricsCsvResult result = MetricsCsvProcessor.ProcessFile(rawPath, CleanDirectory);
        if (!result.Success)
        {
            Debug.LogError("Metrics log failed validation for " + runId + "\n" + string.Join("\n", result.Errors.ToArray()));
            return;
        }

        Debug.Log("Metrics log " + result.RowCount + " rows -> " + result.OutputPath);
    }

    void OnApplicationQuit()
    {
        Flush();
    }
}
