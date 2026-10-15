using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Points a copy's references at the copy's own objects. Unity's Instantiate already does this inside one
    /// cloned tree; this does it across trees cloned separately, e.g. player 2's V1 still pointing at player 1's
    /// crosshair (on the shared overlay) after player 2 got their own crosshair.
    /// </summary>
    internal sealed class ReferenceRemap
    {
        private readonly Dictionary<Object, Object> map = new Dictionary<Object, Object>();
        private static readonly Assembly GameAssembly = typeof(NewMovement).Assembly;

        public int Count => this.map.Count;

        /// <summary>Every original object and its twin.</summary>
        public IEnumerable<KeyValuePair<Object, Object>> Pairs => this.map;

        /// <summary>Maps every object and component in <paramref name="from"/> to its twin in <paramref name="to"/>.</summary>
        public void AddTree(Transform from, Transform to)
        {
            if (from == null || to == null)
            {
                return;
            }
            this.map[from.gameObject] = to.gameObject;
            // Pair components by type and order of appearance: the copy may lack some (removed level-wide
            // singletons) or have extra (our SplitOwner tag).
            Dictionary<Type, Queue<Component>> twins = new Dictionary<Type, Queue<Component>>();
            foreach (Component component in to.GetComponents<Component>())
            {
                if (component == null)
                {
                    continue;
                }
                if (!twins.TryGetValue(component.GetType(), out Queue<Component> queue))
                {
                    twins[component.GetType()] = queue = new Queue<Component>();
                }
                queue.Enqueue(component);
            }
            foreach (Component component in from.GetComponents<Component>())
            {
                if (component != null && twins.TryGetValue(component.GetType(), out Queue<Component> queue) && queue.Count > 0)
                {
                    this.map[component] = queue.Dequeue();
                }
            }
            if (from.childCount != to.childCount)
            {
                Plugin.Log.LogWarning($"Remap: {Dump.PathOf(from)} has {from.childCount} children but its copy has {to.childCount}");
            }
            for (int i = 0; i < from.childCount && i < to.childCount; i++)
            {
                this.AddTree(from.GetChild(i), to.GetChild(i));
            }
        }

        /// <summary>Rewrites references to mapped objects in every game component under <paramref name="root"/>.</summary>
        public int Apply(GameObject root)
        {
            int changed = 0;
            foreach (MonoBehaviour behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null)
                {
                    continue;
                }
                for (Type type = behaviour.GetType(); type != null && type.Assembly == GameAssembly; type = type.BaseType)
                {
                    foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        changed += this.Rewrite(behaviour, field);
                    }
                }
            }
            return changed;
        }

        private int Rewrite(object owner, FieldInfo field)
        {
            Type type = field.FieldType;
            if (typeof(Object).IsAssignableFrom(type))
            {
                if (field.GetValue(owner) is Object value && value != null && this.map.TryGetValue(value, out Object twin) && type.IsInstanceOfType(twin))
                {
                    field.SetValue(owner, twin);
                    return 1;
                }
                return 0;
            }
            if (type.IsArray && typeof(Object).IsAssignableFrom(type.GetElementType()))
            {
                return field.GetValue(owner) is Array array ? this.RewriteList(array, type.GetElementType()) : 0;
            }
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>) && typeof(Object).IsAssignableFrom(type.GetGenericArguments()[0]))
            {
                return field.GetValue(owner) is IList list ? this.RewriteList(list, type.GetGenericArguments()[0]) : 0;
            }
            return 0;
        }

        private int RewriteList(IList list, Type elementType)
        {
            int changed = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is Object value && value != null && this.map.TryGetValue(value, out Object twin) && elementType.IsInstanceOfType(twin))
                {
                    list[i] = twin;
                    changed++;
                }
            }
            return changed;
        }
    }
}
