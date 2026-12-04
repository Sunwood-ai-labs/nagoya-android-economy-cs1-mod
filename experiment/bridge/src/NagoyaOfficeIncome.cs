using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;

namespace SkylinesAgentBridge
{
    internal static class NagoyaOfficeIncome
    {
        private const string Owner = "sunwood.nagoya.office-income-observation";
        private static Harmony observer;
        [ThreadStatic] private static ushort office;
        private static readonly Dictionary<ushort, long> collected = new Dictionary<ushort, long>();
        private static readonly Dictionary<ushort, int> entries = new Dictionary<ushort, int>();

        internal static CommandResult Read()
        {
            if (observer == null)
            {
                Harmony patch = new Harmony(Owner);
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
                MethodInfo step = typeof(OfficeBuildingAI).GetMethod("SimulationStepActive", flags, null,
                    new[] { typeof(ushort), typeof(Building).MakeByRefType(), typeof(Building.Frame).MakeByRefType() }, null);
                MethodInfo tax = typeof(EconomyManager).GetMethod("AddPrivateIncome", flags, null,
                    new[] { typeof(int), typeof(ItemClass.Service), typeof(ItemClass.SubService), typeof(ItemClass.Level), typeof(int) }, null);
                if (step == null || tax == null) return CommandResult.Fail("Office income methods are unavailable.");
                try
                {
                    patch.Patch(step, Hook("Enter"), null, null, Hook("Leave"));
                    patch.Patch(tax, null, Hook("AfterPrivateIncome"), null, null);
                    observer = patch;
                }
                catch (Exception)
                {
                    patch.UnpatchAll(Owner);
                    throw;
                }
            }

            var result = new StringBuilder("{\"ok\":true,\"offices\":[");
            var ids = new List<ushort>(collected.Keys);
            ids.Sort();
            foreach (ushort id in ids)
            {
                if (result[result.Length - 1] != '[') result.Append(',');
                result.Append("{\"id\":").Append(id).Append(",\"collected\":").Append(collected[id])
                    .Append(",\"entries\":").Append(entries[id]).Append('}');
            }
            return CommandResult.FromJson(result.Append("]}").ToString());
        }

        private static HarmonyMethod Hook(string name)
        {
            return new HarmonyMethod(typeof(NagoyaOfficeIncome).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic));
        }

        private static void Enter(ushort __0, out ushort __state)
        {
            __state = office;
            office = __0;
        }

        private static Exception Leave(Exception __exception, ushort __state)
        {
            office = __state;
            return __exception;
        }

        private static void AfterPrivateIncome(ItemClass.Service __1, int __result)
        {
            if (office == 0 || __1 != ItemClass.Service.Office || __result <= 0) return;
            long earned;
            int count;
            collected.TryGetValue(office, out earned);
            entries.TryGetValue(office, out count);
            collected[office] = earned + __result;
            entries[office] = count + 1;
        }
    }
}
