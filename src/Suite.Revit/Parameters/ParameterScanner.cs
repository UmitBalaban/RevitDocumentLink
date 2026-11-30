using Autodesk.Revit.DB;
using DocumentLink.Core.Models;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>Builds the union of instance + type parameters for a set of elements, with coverage. API context.</summary>
public static class ParameterScanner
{
    private sealed class Acc
    {
        public required ParamInfo Info;
        public int Count;
        public int LastElement = -1;
    }

    public static List<ParamInfo> Scan(Document doc, IReadOnlyList<Element> elements)
    {
        var map = new Dictionary<string, Acc>();
        // Built-in parameters have negative ids; caching their key avoids BuiltInParameter.ToString() per element.
        var builtInKeys = new Dictionary<(ParamScope, long), string>();
        var typeAccs = new Dictionary<long, List<Acc>>();

        for (var i = 0; i < elements.Count; i++)
        {
            var e = elements[i];
            foreach (Parameter p in e.Parameters)
                Count(Get(p, ParamScope.Instance), i);

            var t = ParamResolver.GetType(e);
            if (t is null) continue;
            if (!typeAccs.TryGetValue(t.Id.Id(), out var accs))
            {
                accs = new List<Acc>();
                foreach (Parameter p in t.Parameters)
                    if (Get(p, ParamScope.Type) is { } a) accs.Add(a);
                typeAccs[t.Id.Id()] = accs;
            }
            foreach (var a in accs) Count(a, i);
        }

        foreach (var a in map.Values)
        {
            a.Info.Coverage = a.Count;
            a.Info.Total = elements.Count;
        }

        return map.Values.Select(a => a.Info)
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(p => p.Scope)
            .ToList();

        static void Count(Acc? a, int element)
        {
            if (a is null || a.LastElement == element) return;
            a.LastElement = element;
            a.Count++;
        }

        Acc? Get(Parameter p, ParamScope scope)
        {
            if (p.Definition is null) return null;
            var id = p.Id.Id();
            string key;
            if (id < 0)
            {
                if (!builtInKeys.TryGetValue((scope, id), out key!))
                    builtInKeys[(scope, id)] = key = ParamResolver.KeyOf(p, scope).ToString();
            }
            else key = ParamResolver.KeyOf(p, scope).ToString();

            if (!map.TryGetValue(key, out var acc))
                map[key] = acc = new Acc { Info = ParamResolver.Describe(p, scope, doc) };
            return acc;
        }
    }
}
