using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static partial class NagoyaWideZoning
    {
        private const string NativeAssemblyVersion = "34370a81-9d28-47db-b3d0-af5b4ab4c9a1";
        private static readonly Dictionary<MethodBase, Dictionary<int, Change>> changes =
            new Dictionary<MethodBase, Dictionary<int, Change>>();

        private sealed class Change
        {
            internal int At;
            internal int Argument;
            internal string Opcode;
            internal string Operand;
            internal string Helper;

            internal Change(int at, string opcode, string operand, int argument, string helper)
            {
                At = at;
                Opcode = opcode;
                Operand = operand;
                Argument = argument;
                Helper = helper;
            }
        }

        private static Dictionary<MethodBase, Dictionary<int, Change>> GetPatches()
        {
            changes.Clear();
            AddGeometryPatches();
            AddGridPatches();
            Add(typeof(ZoneTool),"Snap",6,new Change(111,"ldc.i4.0","",6,"FarInt"));
            Add(typeof(ZoneTool),"CalculateFillBuffer",8,new Change(244,"ldc.i4.4","",5,"Columns"));
            Add(typeof(ZoneTool),"ApplyFillBuffer",5,new Change(219,"ldc.i4.4","",5,"Columns"));
            Add(typeof(ZoneTool),"ApplyZoning",3,new Change(151,"ldc.i4.4","",2,"Columns"));
            Add(typeof(ZoneTool),"ApplyBrush",4,new Change(128,"ldc.i4.4","",2,"Columns"));
            Add(typeof(ZoneManager),"CheckSpace",9,new Change(356,"ldc.i4.4","",1,"ColumnsForId"));
            Add(typeof(Building),"CheckZoning",5,
                new Change(265,"ldc.i4.4","",5,"Columns"),
                new Change(231,"ldloc.s","",5,"MissingFrontage"));
            Add(typeof(ZoneBlock),"CheckBlock",9,
                new Change(74,"stfld","",3,"ExtendVector"),
                new Change(84,"stfld","",3,"ExtendVector"),
                new Change(306,"ldc.i4.4","",3,"Columns"));
            return changes;
        }

        private static void Add(Type type, string name, int parameterCount, params Change[] edits)
        {
            var flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            MethodBase target = null;
            foreach (var method in type.GetMethods(flags))
                if (method.Name == name && method.GetParameters().Length == parameterCount)
                {
                    if (target != null) throw new AmbiguousMatchException(type.Name + "." + name);
                    target = method;
                }
            if (target == null) throw new MissingMethodException(type.Name,name);
            Dictionary<int,Change> set;
            if (!changes.TryGetValue(target,out set))
            {
                set=new Dictionary<int,Change>();
                changes.Add(target,set);
            }
            foreach (var edit in edits) set.Add(edit.At,edit);
        }

        private static int ColumnsForId(ushort id)
        {
            return Columns(ref ZoneManager.instance.m_blocks.m_buffer[id]);
        }

        private static Vector2 ExtendVector(Vector2 current, ref ZoneBlock block)
        {
            return current + new Vector2(Mathf.Cos(block.m_angle), Mathf.Sin(block.m_angle)) * (Far(ref block) * 8f);
        }

        private static IEnumerable<CodeInstruction> RewriteDepth(IEnumerable<CodeInstruction> sequence, MethodBase original)
        {
            var code = new List<CodeInstruction>(sequence);
            Dictionary<int,Change> edits = changes[original];
            foreach (var pair in edits)
            {
                CodeInstruction input = code[pair.Key];
                if (input.opcode.Name != pair.Value.Opcode || (pair.Value.Operand.Length != 0 &&
                    Convert.ToString(input.operand,System.Globalization.CultureInfo.InvariantCulture) != pair.Value.Operand))
                    throw new InvalidOperationException("Unexpected native zoning instruction at " + original.DeclaringType.Name +
                        "." + original.Name + " #" + pair.Key + " (" + input + ").");
            }
            for (int i = 0; i < code.Count; i++)
            {
                CodeInstruction input = code[i];
                Change edit;
                if (!edits.TryGetValue(i,out edit))
                {
                    yield return input;
                    continue;
                }
                if (edit.Helper == "MissingFrontage")
                {
                    yield return input;
                    yield return new CodeInstruction(OpCodes.Ldarg_0,null);
                    yield return new CodeInstruction(OpCodes.Ldarg_S,(byte)5);
                    yield return new CodeInstruction(OpCodes.Call,typeof(NagoyaWideZoning).GetMethod(
                        edit.Helper,BindingFlags.Static | BindingFlags.NonPublic));
                    continue;
                }
                if (edit.Argument < 0)
                {
                    var replace = new CodeInstruction(OpCodes.Call, typeof(NagoyaWideZoning).GetMethod(
                        edit.Helper,BindingFlags.Static | BindingFlags.NonPublic));
                    replace.labels.AddRange(input.labels);
                    replace.blocks.AddRange(input.blocks);
                    yield return replace;
                    continue;
                }
                var load = edit.Argument == 0 ? new CodeInstruction(OpCodes.Ldarg_0,null) :
                    edit.Argument == 1 ? new CodeInstruction(OpCodes.Ldarg_1,null) :
                    edit.Argument == 2 ? new CodeInstruction(OpCodes.Ldarg_2,null) :
                    edit.Argument == 3 ? new CodeInstruction(OpCodes.Ldarg_3,null) :
                    new CodeInstruction(OpCodes.Ldarg_S,(byte)edit.Argument);
                load.labels.AddRange(input.labels);
                load.blocks.AddRange(input.blocks);
                var helper = typeof(NagoyaWideZoning).GetMethod(edit.Helper,BindingFlags.Static | BindingFlags.NonPublic);
                if (helper == null) throw new MissingMethodException(edit.Helper);
                yield return load;
                yield return new CodeInstruction(OpCodes.Call,helper);
                if (edit.Helper == "ExtendVector") yield return new CodeInstruction(input.opcode,input.operand);
            }
        }
    }
}

