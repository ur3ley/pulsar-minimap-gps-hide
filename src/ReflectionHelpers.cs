using System;
using System.Collections;
using System.Reflection;
using Sandbox.Game.World;

namespace MinimapGpsHide
{
    /// <summary>
    /// Shared, fully guarded reflection helpers for reading live mod session components.
    /// Every method swallows reflection errors and returns a safe default.
    /// </summary>
    internal static class ReflectionHelpers
    {
        /// <summary>
        /// Finds a session component by its type full name:
        /// MySession.GetComponentByTypeName(fullName), then shortName, then scan of
        /// private MySession.m_sessionComponents (CachingDictionary of Type -> component).
        /// </summary>
        public static object FindSessionComponent(object session, string fullTypeName, string shortTypeName)
        {
            MySession ms = session as MySession;
            if (ms == null)
                return null;

            try
            {
                object comp = ms.GetComponentByTypeName(fullTypeName);
                if (comp != null)
                    return comp;
                if (!string.IsNullOrEmpty(shortTypeName))
                {
                    comp = ms.GetComponentByTypeName(shortTypeName);
                    if (comp != null)
                        return comp;
                }
            }
            catch
            {
            }

            try
            {
                FieldInfo field = FindField(session.GetType(), "m_sessionComponents");
                if (field == null)
                    return null;
                object dict = field.GetValue(session);
                IEnumerable enumerable = dict as IEnumerable;
                if (enumerable == null)
                    return null;

                foreach (object kv in enumerable)
                {
                    if (kv == null)
                        continue;
                    Type kvType = kv.GetType();
                    PropertyInfo keyProp = kvType.GetProperty("Key");
                    PropertyInfo valProp = kvType.GetProperty("Value");
                    if (keyProp == null || valProp == null)
                        continue;
                    Type keyType = keyProp.GetValue(kv, null) as Type;
                    if (keyType == null)
                        continue;
                    string fullName = keyType.FullName;
                    if (string.Equals(fullName, fullTypeName, StringComparison.OrdinalIgnoreCase)
                        || (!string.IsNullOrEmpty(shortTypeName)
                            && string.Equals(keyType.Name, shortTypeName, StringComparison.OrdinalIgnoreCase)))
                    {
                        object val = valProp.GetValue(kv, null);
                        if (val != null)
                            return val;
                    }
                }
            }
            catch
            {
            }

            return null;
        }

        /// <summary>
        /// Finds a Type by full name among currently loaded assemblies (mod script assemblies included).
        /// Scans from newest to oldest: Space Engineers compiles mod scripts per session and old
        /// script assemblies stay loaded in the AppDomain, so the last loaded assembly owns the
        /// current session's script types.
        /// </summary>
        public static Type FindLoadedType(string fullName)
        {
            if (string.IsNullOrEmpty(fullName))
                return null;
            try
            {
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = assemblies.Length - 1; i >= 0; i--)
                {
                    try
                    {
                        Type type = assemblies[i].GetType(fullName, false);
                        if (type != null)
                            return type;
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        public static FieldInfo FindField(Type type, string name)
        {
            while (type != null)
            {
                FieldInfo field = type.GetField(
                    name,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly
                );
                if (field != null)
                    return field;
                type = type.BaseType;
            }
            return null;
        }

        public static PropertyInfo FindProperty(Type type, string name)
        {
            while (type != null)
            {
                PropertyInfo prop = type.GetProperty(
                    name,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly
                );
                if (prop != null)
                    return prop;
                type = type.BaseType;
            }
            return null;
        }

        public static object GetMemberValue(Type type, object instance, string name)
        {
            try
            {
                FieldInfo field = FindField(type, name);
                if (field != null)
                    return field.GetValue(instance);
                PropertyInfo prop = FindProperty(type, name);
                if (prop != null && prop.CanRead && prop.GetIndexParameters().Length == 0)
                    return prop.GetValue(instance, null);
            }
            catch
            {
            }
            return null;
        }

        public static bool GetBool(Type type, object instance, string name, bool defaultValue)
        {
            object value = GetMemberValue(type, instance, name);
            if (value is bool)
                return (bool)value;
            return defaultValue;
        }

        public static double GetDouble(Type type, object instance, string name, double defaultValue)
        {
            object value = GetMemberValue(type, instance, name);
            if (value is double)
                return (double)value;
            if (value is float)
                return (float)value;
            if (value is int)
                return (int)value;
            if (value is long)
                return (long)value;
            if (value is decimal)
                return (double)(decimal)value;
            return defaultValue;
        }
    }
}
