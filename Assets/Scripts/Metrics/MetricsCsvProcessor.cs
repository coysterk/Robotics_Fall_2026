using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace WarehouseMetrics
{
    public sealed class MetricsCsvResult
    {
        public bool Success { get; private set; }
        public string SourcePath { get; private set; }
        public string OutputPath { get; private set; }
        public int RowCount { get; private set; }
        public List<string> Errors { get; private set; }

        internal MetricsCsvResult(string sourcePath, string outputPath, int rowCount, List<string> errors)
        {
            SourcePath = sourcePath;
            OutputPath = outputPath;
            RowCount = rowCount;
            Errors = errors;
            Success = errors.Count == 0;
        }
    }

    public static class MetricsCsvProcessor
    {
        public static readonly string[] RequiredFields =
        {
            "tick", "robot_id", "task_id", "event_type", "cell_x", "cell_y"
        };

        public static readonly string[] OptionalFields =
        {
            "run_id", "seed", "allocator", "planner", "fleet_size", "detail"
        };

        private static readonly HashSet<string> EventTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "task_arrived", "task_assigned", "move", "pickup_start", "pickup_complete",
            "dropoff_start", "dropoff_complete", "task_complete", "idle", "conflict",
            "stall", "replan"
        };

        private static readonly HashSet<string> NoRobotEvents = new HashSet<string>(StringComparer.Ordinal)
        {
            "task_arrived"
        };

        private static readonly HashSet<string> NoTaskEvents = new HashSet<string>(StringComparer.Ordinal)
        {
            "idle", "stall"
        };

        public static List<string> ValidateRows(
            IList<string> fieldNames,
            IList<Dictionary<string, string>> rows)
        {
            var errors = new List<string>();
            var availableFields = new HashSet<string>(fieldNames, StringComparer.Ordinal);
            var missingFields = new List<string>();

            foreach (string field in RequiredFields)
            {
                if (!availableFields.Contains(field))
                {
                    missingFields.Add(field);
                }
            }

            if (missingFields.Count > 0)
            {
                errors.Add("missing required columns: " + string.Join(", ", missingFields.ToArray()));
                return errors;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int index = 0; index < rows.Count; index++)
            {
                int lineNumber = index + 2;
                Dictionary<string, string> row = rows[index];

                foreach (string field in RequiredFields)
                {
                    if (!row.ContainsKey(field))
                    {
                        errors.Add("line " + lineNumber + ": missing " + field);
                    }
                }

                string tickRaw = GetValue(row, "tick");
                int tick;
                bool validTick = int.TryParse(
                    tickRaw,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out tick) && tick >= 0;
                if (!validTick)
                {
                    errors.Add("line " + lineNumber + ": tick must be an int >= 0, got " + Quote(tickRaw));
                }

                string eventType = GetValue(row, "event_type").Trim();
                if (!EventTypes.Contains(eventType))
                {
                    errors.Add("line " + lineNumber + ": unknown event_type " + Quote(eventType));
                }

                string robotId = GetValue(row, "robot_id").Trim();
                string taskId = GetValue(row, "task_id").Trim();
                if (IsBlank(robotId) && !NoRobotEvents.Contains(eventType))
                {
                    errors.Add("line " + lineNumber + ": robot_id required for " +
                               (eventType.Length == 0 ? "event" : eventType));
                }
                if (robotId.Length > 0 && !HasNumericSuffix(robotId, 'r'))
                {
                    errors.Add("line " + lineNumber + ": robot_id must look like r0, got " + Quote(robotId));
                }
                if (IsBlank(taskId) && !NoTaskEvents.Contains(eventType))
                {
                    errors.Add("line " + lineNumber + ": task_id required for " +
                               (eventType.Length == 0 ? "event" : eventType));
                }
                if (taskId.Length > 0 && !HasNumericSuffix(taskId, 't'))
                {
                    errors.Add("line " + lineNumber + ": task_id must look like t12, got " + Quote(taskId));
                }

                foreach (string axis in new[] { "cell_x", "cell_y" })
                {
                    string raw = GetValue(row, axis);
                    int value;
                    if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                    {
                        errors.Add("line " + lineNumber + ": " + axis + " must be an int, got " + Quote(raw));
                    }
                    else if (value < -1)
                    {
                        errors.Add("line " + lineNumber + ": " + axis + " must be >= -1, got " + value);
                    }
                }

                if (validTick && robotId.Length > 0 && eventType.Length > 0)
                {
                    string key = string.Join("\u001f", new[]
                    {
                        tick.ToString(CultureInfo.InvariantCulture),
                        robotId,
                        eventType,
                        taskId,
                        GetValue(row, "cell_x"),
                        GetValue(row, "cell_y")
                    });
                    if (!seen.Add(key))
                    {
                        errors.Add("line " + lineNumber + ": duplicate event (" + tick + ", " + robotId +
                                   ", " + eventType + ", " + taskId + ", " +
                                   GetValue(row, "cell_x") + ", " + GetValue(row, "cell_y") + ")");
                    }
                }

                string seed = GetValue(row, "seed").Trim();
                int parsedSeed;
                if (seed.Length > 0 && !int.TryParse(seed, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedSeed))
                {
                    errors.Add("line " + lineNumber + ": seed must be an int, got " + Quote(seed));
                }

                string fleetSize = GetValue(row, "fleet_size").Trim();
                int parsedFleetSize;
                if (fleetSize.Length > 0 &&
                    (!int.TryParse(fleetSize, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedFleetSize) ||
                     parsedFleetSize <= 0))
                {
                    errors.Add("line " + lineNumber + ": fleet_size must be a positive int, got " + Quote(fleetSize));
                }
            }

            if (rows.Count == 0)
            {
                errors.Add("no data rows");
            }

            return errors;
        }

        public static List<Dictionary<string, string>> CleanRows(
            IList<Dictionary<string, string>> rows)
        {
            var cleaned = new List<Dictionary<string, string>>();
            foreach (Dictionary<string, string> row in rows)
            {
                var item = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (string field in RequiredFields)
                {
                    item[field] = GetValue(row, field).Trim();
                }
                foreach (string field in OptionalFields)
                {
                    item[field] = GetValue(row, field).Trim();
                }

                item["tick"] = ParseInt(item["tick"]).ToString(CultureInfo.InvariantCulture);
                item["cell_x"] = ParseInt(item["cell_x"]).ToString(CultureInfo.InvariantCulture);
                item["cell_y"] = ParseInt(item["cell_y"]).ToString(CultureInfo.InvariantCulture);
                if (item["seed"].Length > 0)
                {
                    item["seed"] = ParseInt(item["seed"]).ToString(CultureInfo.InvariantCulture);
                }
                if (item["fleet_size"].Length > 0)
                {
                    item["fleet_size"] = ParseInt(item["fleet_size"]).ToString(CultureInfo.InvariantCulture);
                }

                cleaned.Add(item);
            }

            cleaned.Sort(delegate(Dictionary<string, string> left, Dictionary<string, string> right)
            {
                int compare = ParseInt(left["tick"]).CompareTo(ParseInt(right["tick"]));
                if (compare != 0) return compare;
                compare = StringComparer.Ordinal.Compare(left["robot_id"], right["robot_id"]);
                if (compare != 0) return compare;
                compare = StringComparer.Ordinal.Compare(left["event_type"], right["event_type"]);
                if (compare != 0) return compare;
                return StringComparer.Ordinal.Compare(left["task_id"], right["task_id"]);
            });

            return cleaned;
        }

        public static MetricsCsvResult ProcessFile(string sourcePath, string destinationDirectory)
        {
            List<string> fieldNames;
            List<Dictionary<string, string>> rows = ReadCsv(sourcePath, out fieldNames);
            List<string> errors = ValidateRows(fieldNames, rows);
            if (errors.Count > 0)
            {
                return new MetricsCsvResult(sourcePath, null, 0, errors);
            }

            List<Dictionary<string, string>> cleaned = CleanRows(rows);
            string runId = cleaned[0]["run_id"];
            if (runId.Length == 0)
            {
                runId = Path.GetFileNameWithoutExtension(sourcePath);
            }

            string outputPath = Path.Combine(destinationDirectory, runId + ".csv");
            WriteCsv(outputPath, cleaned);
            return new MetricsCsvResult(sourcePath, outputPath, cleaned.Count, errors);
        }

        public static List<Dictionary<string, string>> ReadCsv(
            string path,
            out List<string> fieldNames)
        {
            using (var reader = new StreamReader(path, Encoding.UTF8, true))
            {
                List<List<string>> records = ParseCsv(reader);
                fieldNames = records.Count == 0
                    ? new List<string>()
                    : TrimValues(records[0]);

                var rows = new List<Dictionary<string, string>>();
                for (int rowIndex = 1; rowIndex < records.Count; rowIndex++)
                {
                    var row = new Dictionary<string, string>(StringComparer.Ordinal);
                    List<string> values = records[rowIndex];
                    for (int column = 0; column < fieldNames.Count; column++)
                    {
                        string value = column < values.Count ? values[column] : "";
                        row[fieldNames[column]] = value.Trim();
                    }
                    rows.Add(row);
                }

                return rows;
            }
        }

        public static void WriteCsv(string path, IList<Dictionary<string, string>> rows)
        {
            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            using (var writer = new StreamWriter(path, false, new UTF8Encoding(false)))
            {
                var headers = new List<string>(RequiredFields);
                headers.AddRange(OptionalFields);
                WriteRecord(writer, headers);

                foreach (Dictionary<string, string> row in rows)
                {
                    var values = new List<string>(headers.Count);
                    foreach (string header in headers)
                    {
                        values.Add(GetValue(row, header));
                    }
                    WriteRecord(writer, values);
                }
            }
        }

        private static List<List<string>> ParseCsv(TextReader reader)
        {
            var records = new List<List<string>>();
            var record = new List<string>();
            var field = new StringBuilder();
            bool inQuotes = false;
            bool recordStarted = false;
            int current;

            while ((current = reader.Read()) != -1)
            {
                char character = (char)current;
                recordStarted = true;

                if (inQuotes)
                {
                    if (character == '"')
                    {
                        if (reader.Peek() == '"')
                        {
                            reader.Read();
                            field.Append('"');
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        field.Append(character);
                    }
                }
                else if (character == '"' && field.Length == 0)
                {
                    inQuotes = true;
                }
                else if (character == ',')
                {
                    record.Add(field.ToString());
                    field.Length = 0;
                }
                else if (character == '\r' || character == '\n')
                {
                    if (character == '\r' && reader.Peek() == '\n')
                    {
                        reader.Read();
                    }
                    record.Add(field.ToString());
                    records.Add(record);
                    record = new List<string>();
                    field.Length = 0;
                    recordStarted = false;
                }
                else
                {
                    field.Append(character);
                }
            }

            if (inQuotes)
            {
                throw new FormatException("CSV contains an unterminated quoted field.");
            }
            if (recordStarted || field.Length > 0 || record.Count > 0)
            {
                record.Add(field.ToString());
                records.Add(record);
            }
            return records;
        }

        private static void WriteRecord(TextWriter writer, IList<string> values)
        {
            for (int index = 0; index < values.Count; index++)
            {
                if (index > 0) writer.Write(',');
                string value = values[index] ?? "";
                if (value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0)
                {
                    writer.Write('"');
                    writer.Write(value.Replace("\"", "\"\""));
                    writer.Write('"');
                }
                else
                {
                    writer.Write(value);
                }
            }
            writer.WriteLine();
        }

        private static List<string> TrimValues(IList<string> values)
        {
            var result = new List<string>(values.Count);
            foreach (string value in values)
            {
                result.Add((value ?? "").Trim());
            }
            return result;
        }

        private static string GetValue(Dictionary<string, string> row, string field)
        {
            string value;
            return row.TryGetValue(field, out value) ? value ?? "" : "";
        }

        private static bool IsBlank(string value)
        {
            return string.IsNullOrWhiteSpace(value);
        }

        private static bool HasNumericSuffix(string value, char prefix)
        {
            if (value.Length < 2 || value[0] != prefix) return false;
            for (int index = 1; index < value.Length; index++)
            {
                if (value[index] < '0' || value[index] > '9') return false;
            }
            return true;
        }

        private static int ParseInt(string value)
        {
            return int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);
        }

        private static string Quote(string value)
        {
            return "'" + value.Replace("'", "\\'") + "'";
        }
    }
}
