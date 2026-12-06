using Torch.Commands;
using Torch.Commands.Permissions;
using VRage.Game.ModAPI;
using NLog;
using System.Text;
using Sandbox.Game;
using System;
using System.Collections.Generic;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRageMath;

namespace TorchPlugin
{
    public class Commands : CommandModule
    {
        //private static IPluginConfig Config => Common.Config;
        public static readonly Logger Log = LogManager.GetCurrentClassLogger();
        StringBuilder resultSB = new StringBuilder();

        public Plugin Plugin => (Plugin)Context.Plugin;

        private void Respond(string message)
        {
            Context?.Respond(message);
        }

        // TODO: Replace cmd with the name of your chat command
        // TODO: Implement subcommands as needed
        private void RespondWithHelp()
        {
            Respond("Global Mechanics commands:");
            //Respond("  !gm settings");
            //Respond("    Show current configuration");

            Respond("  !gm discord");
            Respond("    Open the Discord invite in the Steam overlay");

            Respond("  !gm conv");
            Respond("    Count conveyor blocks in the grid group you're looking at");

            //Respond("  !gm scores update");
            //Respond("    Updates factions scores");

            Respond("  !gm scores show [all]");
            Respond("    Show factions scores (add 'all' to include inactive)");

            //Respond("  !gm scores enlistfactions");
            //Respond("    Update factions list");

            Respond("  !gm scores drawpoints");
            Respond("    Draw covered planet points (Earthlike)");

            Respond("  !gm scores delpoints");
            Respond("    Remove covered planet points (Earthlike)");

            //Respond("  !gm gs enable");
            //Respond("    Enables global signals in space");

            //Respond("  !gm gs disable");
            //Respond("    Disables global signals in space");

            //Respond("  !gm gs findgrids");
            //Respond("    Finds detectable grids");

            //Respond("  !gm gs showgrids");
            //Respond("    Shows detectable grids");

            //Respond("  !globalsignals subcmd <name> <value>");
            //Respond("    TODO Your subcommand");
        }

        private void RespondWithInfo()
        {
            StringBuilder sb = new StringBuilder();
            var config = Plugin.Instance.Config;

            sb.AppendLine($"{Plugin.PluginName}:");
            sb.AppendLine($"Global signals: enabled: {Format(config.GlobalSignals)}");
            sb.AppendLine($"Global signals: use connected grids: {Format(config.UseConnectedGrids)}");
            sb.AppendLine($"Global signals: gps description string: '{config.GpsDescriptionString}'");
            sb.AppendLine($"Faction scoring enabled: {Format(config.FactionScore)}");

            Respond(sb.ToString());

            // TODO: Respond with your plugin settings
            // For example:
            //Respond($"custom_setting: {Format(config.CustomSetting)}");
        }


        private static string Format(bool value) => value ? "Yes" : "No";

        // Custom parsers

        private static bool TryParseBool(string text, out bool result)
        {
            switch (text.ToLower())
            {
                case "1":
                case "on":
                case "yes":
                case "y":
                case "true":
                case "t":
                    result = true;
                    return true;

                case "0":
                case "off":
                case "no":
                case "n":
                case "false":
                case "f":
                    result = false;
                    return true;
            }

            result = false;
            return false;
        }


        [Command("gm help", "Global Mechanics: Help")]
        [Permission(MyPromoteLevel.None)]
        public void Help()
        {
            RespondWithHelp();
        }

        [Command("gm settings", "Show current configuration")]
        [Permission(MyPromoteLevel.Admin)]
        public void Info()
        {
            RespondWithInfo();
        }

        [Command("gm discord", "Open the Discord invite in the Steam overlay")]
        [Permission(MyPromoteLevel.None)]
        public void OpenDiscord()
        {
            long playerId = Context?.Player?.IdentityId ?? 0;
            if (playerId == 0)
            {
                Respond("Run !gm discord in game to open the invite.");
                return;
            }

            const string invite = "https://discord.gg/GBaTPxcCjp";
            // Use the Steam link filter for external URLs, as the vote command does.
            string overlayUrl = "https://steamcommunity.com/linkfilter/?url=" + Uri.EscapeDataString(invite);
            MyVisualScriptLogicProvider.OpenSteamOverlay(overlayUrl, playerId);
        }

        [Command("gm scores update", "Updates factions scores")]
        [Permission(MyPromoteLevel.Admin)]
        public void UpdScores()
        {
            if (!Plugin.Config.FactionScore)
            {
                Respond("Faction scoring is disabled in config.");
                return;
            }

            var report = new StringBuilder();
            if (Plugin.TryUpdateFactionScores(report))
                MyVisualScriptLogicProvider.SendChatMessage(report.ToString());
            else
                Respond(report.ToString());
        }

        [Command("gm scores show", "Displays factions scores. Use 'all' to include inactive.")]
        [Permission(MyPromoteLevel.None)]
        public void ShowScores(string arg = null)
        {
            bool showAll = false;

            if (!string.IsNullOrEmpty(arg))
            {
                if (string.Equals(arg, "all", StringComparison.OrdinalIgnoreCase))
                {
                    showAll = true;
                }
                else
                {
                    Respond("Example: !gm scores show all");
                    return;
                }
            }

            var report = Plugin.ShowFactionScores(new StringBuilder(), showAll);
            Respond(report.ToString());
        }

        [Command("gm scores enlistfactions", "Update factions list")]
        [Permission(MyPromoteLevel.Admin)]
        public void UpdFactionsList()
        {
            resultSB.Clear();
            resultSB = Plugin.UpdateFactionsList(resultSB);
            Respond($"{Plugin.PluginName}: Factions List: {resultSB}");
        }

        [Command("gm scores drawpoints", "Draw covered planet points (Earthlike)")]
        [Permission(MyPromoteLevel.None)]
        public void DrawPoints()
        {
            var contextPlayer = Context?.Player;
            if (contextPlayer == null)
                return;

            Plugin.SendTerritoryDebugGpsToAsker(true, contextPlayer.IdentityId);
            Respond($"{Plugin.PluginName}: DrawPoints gps are sent to you. They will disappear in 3 minutes.");
        }

        [Command("gm scores delpoints", "Remove covered planet points (Earthlike)")]
        [Permission(MyPromoteLevel.None)]
        public void RemovePoints()
        {
            var contextPlayer = Context?.Player;
            if (contextPlayer == null)
                return;

            Plugin.SendTerritoryDebugGpsToAsker(false, contextPlayer.IdentityId);
            Respond($"{Plugin.PluginName}: DrawPoints gps are removed.");
        }

        [Command("gm gs enable", "Enables global signals in space")]
        [Permission(MyPromoteLevel.Admin)]
        public void Enable()
        {
            Plugin.Config.GlobalSignals = true;
            RespondWithInfo();
        }

        [Command("gm gs disable", "Disables global signals in space")]
        [Permission(MyPromoteLevel.Admin)]
        public void Disable()
        {
            Plugin.Config.GlobalSignals = false;
            Plugin.RemoveGpsFromAllPlayers();
            RespondWithInfo();
        }

        [Command("gm gs findgrids", "Finds detectable grids")]
        [Permission(MyPromoteLevel.Admin)]
        public void FindGridsCommand(bool connected)
        {            
            Plugin.FindGrids(true);
            Respond("Grids found.");
        }

        [Command("gm gs showgrids", "Shows detectable grids")]
        [Permission(MyPromoteLevel.Admin)]
        public void ShowGridsCommand()
        {
            Plugin.ShowGrids();
            Respond("Grids shown.");
        }

        [Command("gm gs hidegrids", "Hides detectable grids")]
        [Permission(MyPromoteLevel.Admin)]
        public void HideGridsCommand()
        {
            Plugin.RemoveGpsFromAllPlayers();
            Respond("Grids hidden.");
        }

        [Command("gm conv", "Count conveyor blocks in the grid group you're looking at")]
        [Permission(MyPromoteLevel.None)]
        public void CountConveyors()
        {
            var player = Context?.Player;
            if (player == null)
                return;

            var controlled = player.Controller?.ControlledEntity;
            if (controlled == null)
            {
                Respond("You are not controlling anything.");
                return;
            }

            // Raycast from the player's head/camera forward to find the grid.
            var headMatrix = controlled.GetHeadMatrix(true, true, false, false);
            Vector3D from = headMatrix.Translation;
            Vector3D forward = headMatrix.Forward;
            const double range = 100.0;

            IHitInfo hit;
            MyCubeGrid grid = null;
            if (MyAPIGateway.Physics.CastRay(from, from + forward * range, out hit, 15) && hit != null)
                grid = hit.HitEntity as MyCubeGrid;

            if (grid == null)
            {
                Respond("You are not looking at a grid within 100 m.");
                return;
            }

            // Find the mechanical grid group containing the grid.
            var gridsInGroup = new List<MyCubeGrid>();
            foreach (var group in MyCubeGridGroups.Static.Mechanical.Groups)
            {
                bool found = false;
                foreach (var node in group.Nodes)
                {
                    if (node.NodeData == grid)
                    {
                        found = true;
                        break;
                    }
                }
                if (found)
                {
                    foreach (var node in group.Nodes)
                        gridsInGroup.Add(node.NodeData);
                    break;
                }
            }
            if (gridsInGroup.Count == 0)
                gridsInGroup.Add(grid);

            // Count conveyor blocks (tubes + connectors + sorters; ConveyorTurretBase excluded).
            int count = 0;
            foreach (var g in gridsInGroup)
            {
                if (g == null || g.Closed || g.MarkedForClose)
                    continue;
                foreach (var slim in g.GetBlocks())
                {
                    var t = slim.BlockDefinition.Id.TypeId;
                    if (t == typeof(MyObjectBuilder_Conveyor)
                        || t == typeof(MyObjectBuilder_ConveyorConnector)
                        || t == typeof(MyObjectBuilder_ConveyorSorter))
                        count++;
                }
            }

            Respond($"Grid group '{grid.DisplayName}' ({gridsInGroup.Count} grid(s)) has {count} conveyor block(s).");
        }
    }
}