using HarmonyLib;
using System;
using System.Reflection;
using System.Text;
using System.Threading;

namespace SkylinesAgentBridge
{
    internal static class NagoyaHousingTrace
    {
        private const string Owner = "sunwood.nagoya.housing-trace";
        private static Harmony trace;
        private static int incomingOffers;
        private static int incomingUnits;
        private static int outgoingOffers;
        private static int outsideOffers;
        private static int outsideUnits;
        private static int outsideAttempts;
        private static int outsideAccepted;
        private static int cityboundPathTicks;
        private static int cityboundPathScore;
        private static int cityboundZeroScores;

        internal static void Start()
        {
            if (trace != null) return;
            var reason = typeof(TransferManager.TransferReason);
            var offer = typeof(TransferManager.TransferOffer);
            var managerArgs = new[] { reason, offer };
            var outsideArgs = new[] { typeof(ushort), typeof(Building).MakeByRefType(), reason,
                offer, typeof(int), typeof(int), typeof(int) };
            var pathStatusArgs = new[] { typeof(ushort), typeof(Building).MakeByRefType(), typeof(BuildingAI.PathFindType) };
            var patch = new Harmony(Owner);
            try
            {
                patch.Patch(Method(typeof(TransferManager), "AddIncomingOffer", managerArgs),
                    Hook("ReadIncoming"), null, null, null);
                patch.Patch(Method(typeof(TransferManager), "AddOutgoingOffer", managerArgs),
                    Hook("ReadOutgoing"), null, null, null);
                patch.Patch(Method(typeof(OutsideConnectionAI), "StartConnectionTransfer", outsideArgs),
                    null, Hook("ReadOutsideTransfer"), null, null);
                patch.Patch(Method(typeof(OutsideConnectionAI), "TickPathfindStatus", pathStatusArgs),
                    null, Hook("ReadPathStatus"), null, null);
                NagoyaResidentPathTrace.Install(patch);
                trace = patch;
            }
            catch
            {
                patch.UnpatchAll(Owner);
                throw;
            }
        }

        internal static void Stop()
        {
            if (trace == null) return;
            trace.UnpatchAll(Owner);
            trace = null;
        }

        internal static CommandResult Read()
        {
            if (trace == null) return CommandResult.Fail("Launch the Nagoya game with the housing trace enabled.");
            return CommandResult.FromJson("{\"ok\":true," + JsonUtil.StringField("map", NagoyaMapJob.RequestedMap)
                + ",\"incomingOffers\":" + ReadCounter(ref incomingOffers)
                + ",\"incomingUnits\":" + ReadCounter(ref incomingUnits)
                + ",\"outgoingOffers\":" + ReadCounter(ref outgoingOffers)
                + ",\"outsideOffers\":" + ReadCounter(ref outsideOffers)
                + ",\"outsideUnits\":" + ReadCounter(ref outsideUnits)
                + ",\"outsideAttempts\":" + ReadCounter(ref outsideAttempts)
                + ",\"outsideAccepted\":" + ReadCounter(ref outsideAccepted)
                + ",\"cityboundPathTicks\":" + ReadCounter(ref cityboundPathTicks)
                + ",\"cityboundPathScore\":" + ReadCounter(ref cityboundPathScore)
                + ",\"cityboundZeroScores\":" + ReadCounter(ref cityboundZeroScores)
                + ",\"connections\":" + ReadConnections()
                + ",\"residentPaths\":" + NagoyaResidentPathTrace.Read() + "}");
        }

        private static int ReadCounter(ref int counter)
        {
            return Interlocked.CompareExchange(ref counter, 0, 0);
        }

        private static MethodInfo Method(Type type, string name, Type[] arguments)
        {
            var method = type.GetMethod(name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static,
                null, arguments, null);
            if (method == null) throw new MissingMethodException(type.Name, name);
            return method;
        }

        private static HarmonyMethod Hook(string name)
        {
            return new HarmonyMethod(typeof(NagoyaHousingTrace).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static));
        }

        private static bool IsHousing(TransferManager.TransferReason reason)
        {
            return (reason >= TransferManager.TransferReason.Family0 && reason <= TransferManager.TransferReason.Single3)
                || (reason >= TransferManager.TransferReason.Single0B && reason <= TransferManager.TransferReason.Single3B);
        }

        private static void ReadIncoming(TransferManager.TransferReason __0, TransferManager.TransferOffer __1)
        {
            if (!IsHousing(__0)) return;
            Interlocked.Increment(ref incomingOffers);
            Interlocked.Add(ref incomingUnits, __1.Amount);
        }

        private static void ReadOutgoing(TransferManager.TransferReason __0, TransferManager.TransferOffer __1)
        {
            if (!IsHousing(__0)) return;
            Interlocked.Increment(ref outgoingOffers);
            ushort building = __1.Building;
            var manager = BuildingManager.instance;
            if (manager == null || building == 0 || building >= manager.m_buildings.m_buffer.Length) return;
            var info = manager.m_buildings.m_buffer[building].Info;
            if (info == null || !(info.m_buildingAI is OutsideConnectionAI)) return;
            Interlocked.Increment(ref outsideOffers);
            Interlocked.Add(ref outsideUnits, __1.Amount);
        }

        private static void ReadOutsideTransfer(ushort __0, TransferManager.TransferReason __2,
            TransferManager.TransferOffer __3, bool __result)
        {
            if (!IsHousing(__2)) return;
            Interlocked.Increment(ref outsideAttempts);
            if (__result) Interlocked.Increment(ref outsideAccepted);
            NagoyaResidentPathTrace.RecordTransfer(__0, __3.Building, __result);
        }

        private static void ReadPathStatus(BuildingAI.PathFindType __2, int __result)
        {
            if (__2 != BuildingAI.PathFindType.LeavingHuman) return;
            Interlocked.Increment(ref cityboundPathTicks);
            Interlocked.Add(ref cityboundPathScore, __result);
            if (__result == 0) Interlocked.Increment(ref cityboundZeroScores);
        }

        private static string ReadConnections()
        {
            var manager = BuildingManager.instance;
            var registered = manager.GetOutsideConnections();
            var json = new StringBuilder("[");
            for (int i = 0; i < registered.m_size; ++i)
            {
                ushort id = registered.m_buffer[i];
                Building building = manager.m_buildings.m_buffer[id];
                if (building.Info == null) continue;
                var ai = building.Info.m_buildingAI as OutsideConnectionAI;
                if (ai == null) continue;
                if (json.Length > 1) json.Append(',');
                json.Append("{\"id\":").Append(id)
                    .Append(",\"fromOutside\":").Append(JsonUtil.Bool((building.m_flags & Building.Flags.Incoming) != 0))
                    .Append(",\"residentCapacity\":").Append(ai.m_residentCapacity)
                    .Append(",\"cityboundRouteSuccessWeight\":").Append(building.m_incomingProblemTimer)
                    .Append(",\"cityboundRouteFailureWeight\":").Append(building.m_seniors).Append('}');
            }
            return json.Append(']').ToString();
        }
    }
}
