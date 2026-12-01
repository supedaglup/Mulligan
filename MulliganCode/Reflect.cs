using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Mulligan;

/// <summary>
/// Small reflection helpers used by <see cref="GameBridge"/>.
///
/// Everything here is deliberately tolerant: a lookup that fails returns null
/// and records why, rather than throwing. That is the whole point of the
/// design. Slay the Spire 2 is in Early Access and its internals move between
/// patches -- the closest prior art for touching the RNG, sts2-rng-fix, is
/// discontinued because it throws a TypeInitializationException on current
/// builds. Mulligan should lose a feature and say so in the log, never crash a
/// run that is already in progress.
/// </summary>
internal static class Reflect
{
    private const BindingFlags All =
        BindingFlags.Public | BindingFlags.NonPublic |
        BindingFlags.Instance | BindingFlags.Static;

    private static Assembly[]? _assemblies;

    private static Assembly[] Assemblies =>
        _assemblies ??= AppDomain.CurrentDomain.GetAssemblies();

    /// <summary>Refresh the assembly cache. Call once the game has finished loading.</summary>
    public static void Invalidate() => _assemblies = null;

    /// <summary>
    /// Find a type by name. Accepts a full name ("Sts2.Run.RunManager") or a
    /// bare name ("RunManager"), and tries each candidate in order so a
    /// namespace move between patches does not break the lookup.
    /// </summary>
    public static Type? FindType(params string[] candidates)
    {
        foreach (var name in candidates)
        {
            // Fast path: fully qualified.
            var direct = Type.GetType(name, throwOnError: false);
            if (direct != null) return direct;

            foreach (var asm in Assemblies)
            {
                Type?[] types;
                try { types = asm.GetTypes(); }
                catch (ReflectionTypeLoadException ex) { types = ex.Types; }
                catch { continue; }

                foreach (var t in types)
                {
                    if (t == null) continue;
                    if (t.FullName == name || t.Name == name) return t;
                }
            }
        }
        return null;
    }

    public static MethodInfo? FindMethod(Type? owner, params string[] names)
    {
        if (owner == null) return null;
        foreach (var n in names)
        {
            var m = owner.GetMethods(All).FirstOrDefault(x => x.Name == n);
            if (m != null) return m;
        }
        return null;
    }

    /// <summary>Find a method by name and exact parameter count.</summary>
    public static MethodInfo? FindMethod(Type? owner, int paramCount, params string[] names)
    {
        if (owner == null) return null;
        foreach (var n in names)
        {
            var m = owner.GetMethods(All)
                         .FirstOrDefault(x => x.Name == n && x.GetParameters().Length == paramCount);
            if (m != null) return m;
        }
        return null;
    }

    public static PropertyInfo? FindProperty(Type? owner, params string[] names)
    {
        if (owner == null) return null;
        foreach (var n in names)
        {
            var p = owner.GetProperty(n, All);
            if (p != null) return p;
        }
        return null;
    }

    public static FieldInfo? FindField(Type? owner, params string[] names)
    {
        if (owner == null) return null;
        foreach (var n in names)
        {
            var f = owner.GetField(n, All);
            if (f != null) return f;
        }
        return null;
    }

    /// <summary>
    /// Read a property or field by name from an instance (or a static member if
    /// <paramref name="instance"/> is null and <paramref name="owner"/> is given).
    /// </summary>
    public static object? Get(object? instance, string name, Type? owner = null)
    {
        var type = owner ?? instance?.GetType();
        if (type == null) return null;

        var prop = type.GetProperty(name, All);
        if (prop != null && prop.CanRead)
        {
            try { return prop.GetValue(instance); } catch { return null; }
        }

        var field = type.GetField(name, All);
        if (field != null)
        {
            try { return field.GetValue(instance); } catch { return null; }
        }

        return null;
    }

    public static bool TrySet(object? instance, string name, object? value, Type? owner = null)
    {
        var type = owner ?? instance?.GetType();
        if (type == null) return false;

        var prop = type.GetProperty(name, All);
        if (prop != null && prop.CanWrite)
        {
            try { prop.SetValue(instance, value); return true; } catch { return false; }
        }

        var field = type.GetField(name, All);
        if (field != null && !field.IsLiteral)
        {
            try { field.SetValue(instance, value); return true; } catch { return false; }
        }

        return false;
    }

    /// <summary>Invoke a no-argument method if it exists. Returns true if it ran.</summary>
    public static bool TryInvoke(object? instance, Type? owner, out object? result, params string[] names)
    {
        result = null;
        var type = owner ?? instance?.GetType();
        var method = FindMethod(type, 0, names);
        if (method == null) return false;
        try
        {
            result = method.Invoke(method.IsStatic ? null : instance, Array.Empty<object>());
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Call to {type?.Name}.{method.Name}() threw: {ex.InnerException?.Message ?? ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Enumerate the values of an enum type by name, as (name, value) pairs.
    /// Used for RunRngType / PlayerRngType, whose membership changes between
    /// patches -- reading it at runtime beats hardcoding a list.
    /// </summary>
    public static IEnumerable<(string Name, object Value)> EnumValues(Type? enumType)
    {
        if (enumType == null || !enumType.IsEnum) yield break;
        foreach (var name in Enum.GetNames(enumType))
        {
            object? v = null;
            try { v = Enum.Parse(enumType, name); } catch { }
            if (v != null) yield return (name, v);
        }
    }
}
