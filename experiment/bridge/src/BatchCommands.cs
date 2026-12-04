using System.Collections.Generic;
using System.Text;

namespace SkylinesAgentBridge
{
    public static class BatchCommands
    {
        public static CommandResult Execute(string body)
        {
            return Execute(body, null);
        }

        internal static CommandResult Execute(string body, Dictionary<string, ushort> plannedNodes)
        {
            return Execute(body, plannedNodes, false);
        }

        internal static CommandResult Execute(string body, Dictionary<string, ushort> plannedNodes, bool surveyed)
        {
            List<string> commands = JsonUtil.GetObjectArray(body, "commands");
            bool stopOnError = JsonUtil.GetBool(body, "stopOnError", true);
            bool defaultDryRun = JsonUtil.GetBool(body, "dryRun", true);

            if (commands.Count == 0)
            {
                return CommandResult.Fail("Batch request must include a commands array.");
            }

            int limit = surveyed ? 48 : 32;
            if (commands.Count > limit)
            {
                return CommandResult.Fail("Batch command limit is " + limit + ".");
            }

            StringBuilder items = new StringBuilder();
            bool allOk = true;
            int executed = 0;
            var placed = new List<ushort>();

            for (int i = 0; i < commands.Count; i++)
            {
                string command = EnsureDryRunDefault(commands[i], defaultDryRun);
                string type = JsonUtil.GetString(command, "type", "");
                CommandResult result;

                if (surveyed && (type != "build-road" || JsonUtil.GetBool(command, "dryRun", true) != defaultDryRun))
                {
                    result = CommandResult.Fail("Surveyed batches accept only roads with one shared dry-run mode.");
                }
                else if (type == "build-road")
                {
                    result = RoadCommands.BuildRoad(command, plannedNodes, surveyed);
                }
                else if (type == "set-zone")
                {
                    result = ZoneCommands.SetZone(command);
                }
                else
                {
                    result = CommandResult.Fail("Unsupported command type: " + type);
                }

                if (i > 0)
                {
                    items.Append(",");
                }

                items.Append("{\"index\":").Append(i);
                items.Append(",\"type\":\"").Append(JsonUtil.Escape(type)).Append("\"");
                items.Append(",\"result\":").Append(result.Json).Append("}");

                if (result.Ok)
                {
                    executed++;
                    if (surveyed && !defaultDryRun)
                        placed.Add((ushort)JsonUtil.GetNumber(result.Json, "segmentId", 0f));
                }
                else
                {
                    allOk = false;
                    if (stopOnError || surveyed)
                    {
                        AppendSkipped(items, commands, i + 1);
                        break;
                    }
                }
            }

            int reverted = 0;
            if (surveyed && !allOk)
            {
                for (int i = placed.Count - 1; i >= 0; --i)
                {
                    NetManager.instance.ReleaseSegment(placed[i], false);
                    reverted++;
                }
            }
            StringBuilder results = new StringBuilder();
            results.Append("{\"ok\":").Append(JsonUtil.Bool(allOk));
            results.Append(",\"results\":[").Append(items.ToString());
            results.Append("],\"executed\":").Append(executed);
            results.Append(",\"allOk\":").Append(JsonUtil.Bool(allOk));
            if (surveyed) results.Append(",\"revertedSegments\":").Append(reverted);
            results.Append("}");

            return CommandResult.FromJson(results.ToString());
        }

        private static string EnsureDryRunDefault(string command, bool defaultDryRun)
        {
            if (command.IndexOf("\"dryRun\"") >= 0)
            {
                return command;
            }

            int insert = command.LastIndexOf('}');
            if (insert < 0)
            {
                return command;
            }

            string suffix = command.Length > 2 ? "," : "";
            return command.Substring(0, insert) + suffix + "\"dryRun\":" + JsonUtil.Bool(defaultDryRun) + command.Substring(insert);
        }

        private static void AppendSkipped(StringBuilder results, List<string> commands, int start)
        {
            for (int i = start; i < commands.Count; i++)
            {
                string type = JsonUtil.GetString(commands[i], "type", "");
                results.Append(",{\"index\":").Append(i);
                results.Append(",\"type\":\"").Append(JsonUtil.Escape(type)).Append("\"");
                results.Append(",\"skipped\":true}");
            }
        }
    }
}
