using System;
using HarmonyLib;
using Lua;
using MoonSharp.Interpreter;
using UnityEngine;

namespace RavenM.Arcade
{
    /// <summary>
    /// Resolve Ravenscript objects by behaviour name or NamedTarget
    /// </summary>
    public static class ArcadeLuaFind
    {
        static readonly AccessTools.FieldRef<ScriptedBehaviour, ScriptEngine> EngineRef =
            AccessTools.FieldRefAccess<ScriptedBehaviour, ScriptEngine>("engine");

        static readonly AccessTools.FieldRef<LuaClass.Method, DynValue> MethodFunctionRef =
            AccessTools.FieldRefAccess<LuaClass.Method, DynValue>("function");

        public static bool IsAlive(ScriptedBehaviour sb)
        {
            try
            {
                return sb != null && sb.gameObject != null;
            }
            catch
            {
                return false;
            }
        }

        public static string BehaviourNameOf(ScriptedBehaviour sb)
        {
            if (!IsAlive(sb))
                return "";
            try
            {
                var resolve = AccessTools.Method(typeof(ScriptedBehaviour), "ResolveBehaviourName");
                if (resolve != null)
                {
                    string resolved = resolve.Invoke(sb, null) as string;
                    if (!string.IsNullOrEmpty(resolved))
                        return resolved;
                }
            }
            catch { /* ignore */ }

            try
            {
                if (!string.IsNullOrEmpty(sb.behaviour))
                    return sb.behaviour;
            }
            catch { /* ignore */ }

            try
            {
                if (sb.source != null && !string.IsNullOrEmpty(sb.source.name))
                    return sb.source.name;
            }
            catch { /* ignore */ }

            try
            {
                return sb.gameObject != null ? sb.gameObject.name : "";
            }
            catch
            {
                return "";
            }
        }

        public static bool SafeHasMethod(ScriptedBehaviour sb, string methodName)
        {
            if (!IsAlive(sb) || string.IsNullOrEmpty(methodName))
                return false;
            try
            {
                return sb.HasMethod(methodName);
            }
            catch
            {
                return false;
            }
        }

        public static bool MatchesBehaviour(ScriptedBehaviour sb, string behaviourName)
        {
            if (!IsAlive(sb) || string.IsNullOrEmpty(behaviourName))
                return false;

            try
            {
                string name = BehaviourNameOf(sb);
                if (string.Equals(name, behaviourName, StringComparison.OrdinalIgnoreCase))
                    return true;

                try
                {
                    if (sb.gameObject != null
                        && string.Equals(sb.gameObject.name, behaviourName, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch { /* destroyed */ }

                if (behaviourName == "UnlockCardSequence" && SafeHasMethod(sb, "PlayDraw"))
                    return true;
                if (behaviourName == "EquipmentCategory" && SafeHasMethod(sb, "SpawnCards"))
                    return true;
                if (behaviourName == "VehicleCategory" && SafeHasMethod(sb, "SpawnVehicle"))
                    return true;
                if (behaviourName == "VehiclePlateCarousel" && SafeHasMethod(sb, "PrintPlateText"))
                    return true;
                if (behaviourName == "ReinforcementsCategory" && SafeHasMethod(sb, "Randomize"))
                    return true;
                if (behaviourName == "ReinforcementsCounter" && SafeHasMethod(sb, "AddForces"))
                    return true;
                if (behaviourName == "ShopMenu" && SafeHasMethod(sb, "SetupShop"))
                    return true;
                if (behaviourName == "ArcadeLobby" && SafeHasMethod(sb, "SkipTimeline"))
                    return true;
            }
            catch
            {
                return false;
            }

            return false;
        }

        public static ScriptedBehaviour FindByBehaviour(string behaviourName)
        {
            if (string.IsNullOrEmpty(behaviourName))
                return null;

            ScriptedBehaviour fallback = null;
            ScriptedBehaviour[] all;
            try
            {
                all = Resources.FindObjectsOfTypeAll<ScriptedBehaviour>();
            }
            catch
            {
                return null;
            }

            foreach (var sb in all)
            {
                if (!IsAlive(sb))
                    continue;
                if (!MatchesBehaviour(sb, behaviourName))
                    continue;

                try
                {
                    if (sb.gameObject.scene.IsValid() && sb.gameObject.scene.isLoaded)
                        return sb;
                    if (fallback == null)
                        fallback = sb;
                }
                catch
                {
                    if (fallback == null)
                        fallback = sb;
                }
            }

            return fallback;
        }

        public static ScriptedBehaviour FindWithMethod(string methodName)
        {
            if (string.IsNullOrEmpty(methodName))
                return null;
            ScriptedBehaviour[] all;
            try
            {
                all = Resources.FindObjectsOfTypeAll<ScriptedBehaviour>();
            }
            catch
            {
                return null;
            }

            foreach (var sb in all)
            {
                if (!IsAlive(sb))
                    continue;
                try
                {
                    if (!sb.gameObject.scene.IsValid())
                        continue;
                }
                catch { continue; }

                if (SafeHasMethod(sb, methodName))
                    return sb;
            }
            return null;
        }

        public static GameObject ResolveNamedTarget(ScriptedBehaviour host, string targetName)
        {
            return AsGameObject(ResolveNamedTargetValue(host, targetName));
        }

        /// <summary>
        /// Resolve a NamedTarget value to a UnityEngine.Object
        /// </summary>
        public static UnityEngine.Object ResolveNamedTargetValue(ScriptedBehaviour host, string targetName)
        {
            if (!IsAlive(host) || host.targets == null || string.IsNullOrEmpty(targetName))
                return null;

            try
            {
                foreach (var nt in host.targets)
                {
                    if (nt == null || !string.Equals(nt.name, targetName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    return nt.value;
                }
            }
            catch { /* ignore */ }
            return null;
        }

        public static bool TryGetSelfTable(ScriptedBehaviour sb, out Table table)
        {
            table = null;
            if (!IsAlive(sb))
                return false;
            try
            {
                DynValue self = sb.GetSelf();
                if (self == null || self.Type != DataType.Table)
                    return false;
                table = self.Table;
                return table != null;
            }
            catch
            {
                return false;
            }
        }

        public static bool SetSelfField(ScriptedBehaviour sb, string fieldName, DynValue value)
        {
            if (!TryGetSelfTable(sb, out Table table) || string.IsNullOrEmpty(fieldName) || value == null)
                return false;
            try
            {
                table.Set(fieldName, value);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool SetSelfNumber(ScriptedBehaviour sb, string fieldName, double value)
        {
            return SetSelfField(sb, fieldName, DynValue.NewNumber(value));
        }

        public static bool SetSelfBool(ScriptedBehaviour sb, string fieldName, bool value)
        {
            return SetSelfField(sb, fieldName, DynValue.NewBoolean(value));
        }

        public static DynValue GetSelfField(ScriptedBehaviour sb, string fieldName)
        {
            if (!TryGetSelfTable(sb, out Table table) || string.IsNullOrEmpty(fieldName))
                return null;
            try
            {
                return table.Get(fieldName);
            }
            catch
            {
                return null;
            }
        }

        public static GameObject FindGoByNameOrAlias(params string[] names)
        {
            if (names == null || names.Length == 0)
                return null;

            Transform[] all;
            try
            {
                all = Resources.FindObjectsOfTypeAll<Transform>();
            }
            catch
            {
                return null;
            }

            foreach (var t in all)
            {
                if (t == null)
                    continue;
                GameObject go;
                try { go = t.gameObject; }
                catch { continue; }
                if (go == null)
                    continue;
                try
                {
                    if (!go.scene.IsValid())
                        continue;
                }
                catch { continue; }

                string n = go.name ?? "";
                foreach (var want in names)
                {
                    if (string.IsNullOrEmpty(want))
                        continue;
                    if (string.Equals(n, want, StringComparison.OrdinalIgnoreCase))
                        return go;
                }
            }
            return null;
        }

        public static void ActivateHierarchy(GameObject go)
        {
            if (go == null)
                return;
            try
            {
                var t = go.transform;
                while (t != null)
                {
                    if (!t.gameObject.activeSelf)
                        t.gameObject.SetActive(true);
                    t = t.parent;
                }
                if (!go.activeSelf)
                    go.SetActive(true);
            }
            catch { /* ignore */ }
        }

        /// <summary>
        /// Rewrite a chunk-level Lua local (upvalue)
        /// </summary>
        public static bool SetMethodUpvalue(ScriptedBehaviour sb, string methodName, string upvalueName, object value)
        {
            if (!IsAlive(sb) || string.IsNullOrEmpty(methodName) || string.IsNullOrEmpty(upvalueName))
                return false;

            try
            {
                if (!TryGetMethodClosure(sb, methodName, out Closure closure, out ScriptEngine engine))
                    return false;

                DynValue dyn = engine != null
                    ? engine.CreateDynValue(value)
                    : (value is DynValue existing ? existing : UserData.Create(value));

                return AssignClosureUpvalue(closure, upvalueName, dyn);
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeLuaFind] SetMethodUpvalue {methodName}/{upvalueName}: {ex.Message}");
            }
            return false;
        }

        /// <summary>
        /// Read a method upvalue (DynValue)
        /// </summary>
        public static DynValue GetMethodUpvalue(ScriptedBehaviour sb, string methodName, string upvalueName)
        {
            if (!IsAlive(sb) || string.IsNullOrEmpty(methodName) || string.IsNullOrEmpty(upvalueName))
                return null;

            try
            {
                if (!TryGetMethodClosure(sb, methodName, out Closure closure, out _))
                    return null;

                var ctxProp = AccessTools.Property(typeof(Closure), "ClosureContext");
                var ctx = ctxProp?.GetValue(closure, null);
                if (ctx != null)
                {
                    var symbols = AccessTools.Property(ctx.GetType(), "Symbols")?.GetValue(ctx, null) as string[];
                    if (symbols != null)
                    {
                        var getter = AccessTools.Property(ctx.GetType(), "Item");
                        for (int i = 0; i < symbols.Length; i++)
                        {
                            if (!string.Equals(symbols[i], upvalueName, StringComparison.Ordinal))
                                continue;
                            return getter?.GetValue(ctx, new object[] { i }) as DynValue;
                        }
                    }
                }

                int count = closure.GetUpvaluesCount();
                for (int i = 0; i < count; i++)
                {
                    if (!string.Equals(closure.GetUpvalueName(i), upvalueName, StringComparison.Ordinal))
                        continue;
                    var up = closure.GetUpvalue(i);
                    if (up == null)
                        return null;
                    var valueProp = AccessTools.Property(up.GetType(), "Value");
                    if (valueProp != null)
                        return valueProp.GetValue(up, null) as DynValue;
                    return null;
                }
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeLuaFind] GetMethodUpvalue {methodName}/{upvalueName}: {ex.Message}");
            }
            return null;
        }

        /// <summary>
        /// Copy one method's upvalue cell into other methods (same DynValue reference)
        /// </summary>
        public static int SyncMethodUpvalue(
            ScriptedBehaviour sb,
            string sourceMethod,
            string upvalueName,
            params string[] destMethods)
        {
            if (destMethods == null || destMethods.Length == 0)
                return 0;

            DynValue value = GetMethodUpvalue(sb, sourceMethod, upvalueName);
            if (value == null)
                return 0;

            int n = 0;
            foreach (var dest in destMethods)
            {
                if (string.IsNullOrEmpty(dest) || dest == sourceMethod)
                    continue;
                if (SetMethodUpvalue(sb, dest, upvalueName, value))
                    n++;
            }
            return n;
        }

        static bool TryGetMethodClosure(
            ScriptedBehaviour sb,
            string methodName,
            out Closure closure,
            out ScriptEngine engine)
        {
            closure = null;
            engine = null;
            var method = sb.GetMethod(methodName);
            if (method == null || !method)
                return false;

            DynValue fn = MethodFunctionRef(method);
            if (fn == null || fn.Type != DataType.Function)
                return false;

            closure = fn.Function;
            engine = EngineRef(sb);
            return closure != null;
        }

        static bool AssignClosureUpvalue(Closure closure, string upvalueName, DynValue dyn)
        {
            var ctxProp = AccessTools.Property(typeof(Closure), "ClosureContext");
            var ctx = ctxProp?.GetValue(closure, null);
            if (ctx != null)
            {
                var symbols = AccessTools.Property(ctx.GetType(), "Symbols")?.GetValue(ctx, null) as string[];
                if (symbols != null)
                {
                    for (int i = 0; i < symbols.Length; i++)
                    {
                        if (!string.Equals(symbols[i], upvalueName, StringComparison.Ordinal))
                            continue;
                        var setter = AccessTools.Property(ctx.GetType(), "Item");
                        setter?.SetValue(ctx, dyn, new object[] { i });
                        return true;
                    }
                }
            }

            int count = closure.GetUpvaluesCount();
            for (int i = 0; i < count; i++)
            {
                if (!string.Equals(closure.GetUpvalueName(i), upvalueName, StringComparison.Ordinal))
                    continue;
                var up = closure.GetUpvalue(i);
                if (up != null)
                {
                    up.Assign(dyn);
                    return true;
                }
            }
            return false;
        }

        static GameObject AsGameObject(UnityEngine.Object obj)
        {
            if (obj == null)
                return null;
            if (obj is GameObject go)
                return go;
            if (obj is Component c)
                return c.gameObject;
            return null;
        }

        /// <summary>
        /// Invoke ScriptedBehaviour's built-in Lua Start (field <c>start</c>)
        /// </summary>
        public static bool CallBuiltInStart(ScriptedBehaviour sb)
        {
            if (!IsAlive(sb))
                return false;

            try
            {
                var startField = AccessTools.Field(typeof(ScriptedBehaviour), "start");
                object startMethod = startField?.GetValue(sb);
                if (startMethod == null)
                    return false;

                var call = AccessTools.Method(typeof(ScriptedBehaviour), "CallBuiltInMethod");
                if (call == null)
                    return false;

                call.Invoke(sb, new[] { startMethod });
                return true;
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeLuaFind] CallBuiltInStart: {ex.Message}");
                return false;
            }
        }
    }
}
