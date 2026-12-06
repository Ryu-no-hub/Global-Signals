using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Newtonsoft.Json;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;

namespace TorchPlugin
{
    internal sealed class PlanetaryConquest
    {
        private const string BeaconSubtype = "LG_Ship_Mast_3";
        private const string RadarNamespace = "TerritoryBeaconBlock.";
        private const string ChatAuthor = "";
        private readonly Plugin _plugin;
        private readonly Harmony _harmony = new Harmony("GlobalMechanics.PlanetaryConquest");
        private MethodInfo _activationMethod;
        private FieldInfo _lastEnableTicks;
        private IEnumerable _stations;
        private string _statePath;
        private PlanetaryConquestRound _round;
        private long _firstScanTick;
        private DateTime _nextScanUtc;
        private bool _savePending;
        private readonly List<IMyFaction> _activations = new List<IMyFaction>();
        private Dictionary<long, Dictionary<long, string>> _captures;
        private Dictionary<long, List<string>> _contested;

        internal PlanetaryConquest(Plugin plugin)
        {
            _plugin = plugin;
        }

        internal void Start(MySession session, long tick)
        {
            Stop();

            try
            {
                var radarCore = session.GetComponentByTypeName(RadarNamespace + "RadarCore");
                if (radarCore == null)
                    return;

                var radarLogic = radarCore.GetType().Assembly.GetType(RadarNamespace + "RadarLogic", true);
                _lastEnableTicks = AccessTools.Field(radarLogic, "LastEnableTicks");
                _stations = AccessTools.Field(radarLogic, "AllStations")?.GetValue(null) as IEnumerable;
                var activationMethod = AccessTools.Method(radarLogic, "TryEnableWithPriority", new[] { typeof(IMyBeacon) });
                if (_lastEnableTicks?.FieldType != typeof(long) || _stations == null || activationMethod == null)
                    throw new InvalidOperationException("The ESpES Control Stations activation and station registry API could not be resolved.");

                _statePath = Path.Combine(session.CurrentPath, "GlobalMechanics.PlanetaryConquest.json");
                _round = File.Exists(_statePath)
                    ? JsonConvert.DeserializeObject<PlanetaryConquestRound>(File.ReadAllText(_statePath))
                    : new PlanetaryConquestRound();
                if (_round == null || _round.CapturedSinceUtc == null || _round.PendingAnnouncements == null)
                    throw new InvalidDataException("Planetary conquest state is incomplete.");

                _activationMethod = activationMethod;
                _harmony.Patch(_activationMethod,
                    prefix: new HarmonyMethod(typeof(PlanetaryConquest), nameof(BeforeActivation)),
                    postfix: new HarmonyMethod(typeof(PlanetaryConquest), nameof(AfterActivation)));

                // RadarLogic restores enabled stations after its three 100-frame grace cycles.
                _firstScanTick = tick + 600;
            }
            catch (Exception ex)
            {
                Stop();
                _plugin.Log.Error(ex, "Planetary Conquest could not start.");
            }
        }

        internal void Stop()
        {
            if (_activationMethod != null)
                _harmony.Unpatch(_activationMethod, HarmonyPatchType.All, _harmony.Id);

            _activationMethod = null;
            _lastEnableTicks = null;
            _stations = null;
            _round = null;
            _captures = null;
            _contested = null;
            _activations.Clear();
            _nextScanUtc = DateTime.MinValue;
            _savePending = false;
        }

        private static void BeforeActivation(MyGameLogicComponent __instance, IMyBeacon __0, out long __state)
        {
            var conquest = Plugin.Instance?.Conquest;
            __state = conquest?._round != null && __0.BlockDefinition.SubtypeName == BeaconSubtype
                ? (long)conquest._lastEnableTicks.GetValue(__instance)
                : -1;
        }

        private static void AfterActivation(MyGameLogicComponent __instance, IMyBeacon __0, long __state)
        {
            // The mod stamps LastEnableTicks only after successful activation and clears it on disable.
            if (__state != 0)
                return;

            var conquest = Plugin.Instance?.Conquest;
            if (conquest?._round == null)
                return;

            try
            {
                if ((long)conquest._lastEnableTicks.GetValue(__instance) > 0 &&
                    TryGetClaim(__0, out var faction, out _))
                    conquest._activations.Add(faction);
            }
            catch (Exception ex)
            {
                conquest._plugin.Log.Error(ex, "Planetary Conquest could not record a beacon activation.");
            }
        }

        internal void Update(long tick)
        {
            if (_round == null || tick < _firstScanTick)
                return;

            var now = DateTime.UtcNow;
            if (now < _nextScanUtc && _activations.Count == 0)
                return;

            _nextScanUtc = now.AddSeconds(1);
            try
            {
                _captures = ReadCaptures(out var contested);
                _contested = contested;
                var soleFaction = _captures.Count == 1 ? _captures.Keys.Single() : 0;
                var faction = soleFaction == 0 ? null : MySession.Static.Factions.TryGetFactionById(soleFaction);
                var rival = _activations.FirstOrDefault(f => f.FactionId != _round.ContenderFactionId);
                _savePending |= _round.Evaluate(now, soleFaction, faction == null ? null : Label(faction),
                    soleFaction == 0 ? null : _captures[soleFaction], rival == null ? null : Label(rival),
                    hasContestedPlanet: contested.Count > 0);
                _activations.Clear();
                if (_savePending)
                    Save();

                if (_round.PendingAnnouncements.Count > 0 && _plugin.AnyPlayerOnline())
                {
                    foreach (var message in _round.PendingAnnouncements)
                        MyVisualScriptLogicProvider.SendChatMessage(message, ChatAuthor);
                    _round.PendingAnnouncements.Clear();
                    _savePending = true;
                    Save();
                }

                if (_round.DeadlineUtc is DateTime deadline && deadline < _nextScanUtc)
                    _nextScanUtc = deadline;
            }
            catch (Exception ex)
            {
                _plugin.Log.Error(ex, "Planetary Conquest update failed.");
            }
        }

        private Dictionary<long, Dictionary<long, string>> ReadCaptures(out Dictionary<long, List<string>> contested)
        {
            var claimedBy = new Dictionary<long, HashSet<long>>();
            var planetNames = new Dictionary<long, string>();
            foreach (MyGameLogicComponent station in _stations)
            {
                var beacon = station.Entity as IMyBeacon;
                if (beacon == null || beacon.BlockDefinition.SubtypeName != BeaconSubtype ||
                    (long)_lastEnableTicks.GetValue(station) <= 0 ||
                    !TryGetClaim(beacon, out var faction, out var planet))
                    continue;

                if (!claimedBy.TryGetValue(planet.EntityId, out var factions))
                {
                    factions = new HashSet<long>();
                    claimedBy.Add(planet.EntityId, factions);
                    planetNames.Add(planet.EntityId, FactionScoreManager.GetBasePlanetName(planet));
                }
                factions.Add(faction.FactionId);
            }

            var captures = new Dictionary<long, Dictionary<long, string>>();
            contested = new Dictionary<long, List<string>>();
            foreach (var claim in claimedBy)
            {
                if (claim.Value.Count > 1)
                {
                    foreach (var claimant in claim.Value)
                    {
                        if (!contested.TryGetValue(claimant, out var names))
                        {
                            names = new List<string>();
                            contested.Add(claimant, names);
                        }
                        names.Add(planetNames[claim.Key]);
                    }
                    continue;
                }

                long factionId = claim.Value.Single();
                if (!captures.TryGetValue(factionId, out var planets))
                {
                    planets = new Dictionary<long, string>();
                    captures.Add(factionId, planets);
                }
                planets.Add(claim.Key, planetNames[claim.Key]);
            }
            return captures;
        }

        private static bool TryGetClaim(IMyBeacon beacon, out IMyFaction faction, out MyPlanet planet)
        {
            faction = null;
            planet = null;
            var grid = beacon.CubeGrid;
            if (beacon.Closed || beacon.MarkedForClose || !beacon.IsWorking ||
                grid == null || grid.Closed || grid.MarkedForClose || !grid.IsStatic)
                return false;

            var position = grid.GetPosition();
            if (MyAPIGateway.Physics.CalculateNaturalGravityAt(position, out _).LengthSquared() <= 0.06)
                return false;

            planet = MyGamePruningStructure.GetClosestPlanet(position);
            faction = Plugin.ResolveFaction(beacon.OwnerId);
            return planet != null && faction != null;
        }

        internal string GetStatus(DateTime scoredAtUtc)
        {
            if (_round?.Winner != null)
                return $"Game winner: {_round.Winner}!";

            if (_contested?.Count > 0)
                return "Game countdown blocked while any planet is contested.";

            if (_captures != null && _round?.DeadlineUtc is DateTime deadline)
            {
                var contender = MySession.Static.Factions.TryGetFactionById(_round.ContenderFactionId);
                if (contender != null)
                    return FactionScoreReport.FormatCountdown(deadline, scoredAtUtc, Label(contender));
            }

            return null;
        }

        internal void AppendCaptures(StringBuilder output, FactionScoreInfo faction)
        {
            var previous = faction.CapturedPlanets ?? new List<string>();
            if (_captures != null)
            {
                var names = _captures.TryGetValue(faction.FactionId, out var planets)
                    ? planets.Values.Distinct().OrderBy(name => name).ToList()
                    : new List<string>();
                foreach (var name in names.Except(previous))
                    output.AppendLine($"{name} CAPTURED!");
                foreach (var name in previous.Except(names))
                    output.AppendLine($"{name} LOST!");
                faction.CapturedPlanets = names;
            }
            if (faction.CapturedPlanets?.Count > 0)
                output.AppendLine($"Captured planets: {string.Join(", ", faction.CapturedPlanets)}");
            if (_contested != null && _contested.TryGetValue(faction.FactionId, out var contested))
                output.AppendLine($"Contested planets: {string.Join(", ", contested.Distinct().OrderBy(name => name))}");
        }

        private void Save()
        {
            var temporary = _statePath + ".tmp";
            File.WriteAllText(temporary, JsonConvert.SerializeObject(_round, Formatting.Indented));
            if (File.Exists(_statePath))
                File.Replace(temporary, _statePath, null);
            else
                File.Move(temporary, _statePath);
            _savePending = false;
        }

        private static string Label(IMyFaction faction) => $"{faction.Name} [{faction.Tag}]";
    }

    internal sealed class PlanetaryConquestRound
    {
        private static readonly TimeSpan HoldDuration = TimeSpan.FromDays(14);

        public long ContenderFactionId { get; set; }
        public Dictionary<long, DateTime> CapturedSinceUtc { get; set; } = new Dictionary<long, DateTime>();
        public string Winner { get; set; }
        public DateTime? WonUtc { get; set; }
        public List<string> PendingAnnouncements { get; set; } = new List<string>();

        [JsonIgnore]
        internal DateTime? DeadlineUtc => Winner != null || CapturedSinceUtc.Count == 0
            ? (DateTime?)null
            : CapturedSinceUtc.Values.Min() + HoldDuration;

        internal bool Evaluate(DateTime now, long soleFaction, string factionLabel,
            Dictionary<long, string> capturedPlanets, string rivalActivation, bool hasContestedPlanet)
        {
            if (Winner != null)
                return false;

            bool canCountDown = soleFaction != 0 && !hasContestedPlanet;
            bool changed = false;
            if (ContenderFactionId != 0 && (!canCountDown || rivalActivation != null || ContenderFactionId != soleFaction ||
                !CapturedSinceUtc.Keys.Any(capturedPlanets.ContainsKey)))
            {
                string reason;
                if (rivalActivation != null)
                    reason = $"{rivalActivation} successfully activated a Planetary Control Beacon.";
                else if (hasContestedPlanet)
                    reason = "A planet is contested.";
                else
                    reason = "The contender no longer meets the planet capture requirements.";

                PendingAnnouncements.Add($"The victory countdown ended. {reason}");
                ContenderFactionId = 0;
                CapturedSinceUtc.Clear();
                changed = true;
            }

            if (!canCountDown)
                return changed;

            ContenderFactionId = soleFaction;
            foreach (long lost in CapturedSinceUtc.Keys.Where(id => !capturedPlanets.ContainsKey(id)).ToArray())
            {
                CapturedSinceUtc.Remove(lost);
                changed = true;
            }
            foreach (long planetId in capturedPlanets.Keys)
            {
                if (!CapturedSinceUtc.ContainsKey(planetId))
                {
                    CapturedSinceUtc.Add(planetId, now);
                    changed = true;
                }
            }

            if (!(DeadlineUtc is DateTime deadline) || now < deadline)
                return changed;

            var heldPlanet = CapturedSinceUtc.OrderBy(hold => hold.Value).ThenBy(hold => hold.Key).First().Key;
            Winner = factionLabel;
            WonUtc = now;
            PendingAnnouncements.Add($"{Winner} wins the current game after holding {capturedPlanets[heldPlanet]} for 14 days as the only faction with a captured planet!");
            return true;
        }
    }
}
