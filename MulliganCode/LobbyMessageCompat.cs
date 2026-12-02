using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;

namespace Mulligan;

/// <summary>
/// Keeps other mods' additions to the "begin run" message working.
///
/// RitsuLib, which we depend on, patches NetMessageBus.SerializeMessage for this
/// message. The recompiled copy inlines LobbyBeginRunMessage.Serialize, so any
/// other mod's Harmony patch on that method is silently skipped. Acts from the
/// Past's config sub-mod sends its act list that way: without it the host and
/// the clients start in different acts and the first fight diverges.
///
/// The fix makes that one call through an interface, which cannot be inlined.
/// What is sent is otherwise unchanged.
/// </summary>
internal static class LobbyMessageCompat
{
    public static void Install(Harmony harmony)
    {
        try
        {
            InstallCore(harmony);
        }
        catch (Exception ex)
        {
            // Includes the game having moved one of these types.
            Log.Warn($"Begin-run message fix not applied: {ex.Message}");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InstallCore(Harmony harmony)
    {
        var bus = Reflect.FindType("MegaCrit.Sts2.Core.Multiplayer.NetMessageBus", "NetMessageBus");
        var serialize = Reflect.FindMethod(bus, 3, "SerializeMessage");
        if (serialize is not { IsGenericMethodDefinition: true })
        {
            Log.Info("Begin-run message fix not needed here: the send routine has a different shape.");
            return;
        }

        harmony.Patch(
            serialize.MakeGenericMethod(typeof(LobbyBeginRunMessage)),
            transpiler: new HarmonyMethod(typeof(LobbyMessageCompat).GetMethod(
                nameof(Transpile), BindingFlags.Static | BindingFlags.NonPublic)));
    }

    private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();

        var call = code.FindIndex(i =>
            (i.opcode == OpCodes.Callvirt || i.opcode == OpCodes.Call)
            && i.operand is MethodInfo { Name: "Serialize" } m
            && m.GetParameters() is [{ ParameterType: var p }]
            && p == typeof(PacketWriter));

        // Not the shape we know: leave the method exactly as it was.
        if (call < 1 || code[call - 1].opcode != OpCodes.Constrained)
        {
            Log.Warn("Begin-run message fix not applied: the send routine was not recognised.");
            return code;
        }

        // Stack here is (ref message, writer), which is what SerializeVia takes.
        code[call - 1].opcode = OpCodes.Nop;
        code[call - 1].operand = null;
        code[call].opcode = OpCodes.Call;
        code[call].operand = typeof(LobbyMessageCompat).GetMethod(
            nameof(SerializeVia), BindingFlags.Static | BindingFlags.NonPublic);

        Log.Info("Begin-run message fix applied.");
        return code;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void SerializeVia(ref LobbyBeginRunMessage message, PacketWriter writer) =>
        Dispatch(message, writer);

    /// <summary>Optimisation is off so the JIT cannot see through the interface.</summary>
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
    private static void Dispatch(IPacketSerializable message, PacketWriter writer) =>
        message.Serialize(writer);
}
