using System.Collections;
using System.Reflection;

namespace Otomasyon.Desktop.Tests;

/// <summary>
/// The texts something of ours holds on to: in its fields, in those of everything of ours it reaches from there, and in what its event handlers brought along.
/// WPF's own objects are not looked into.
/// </summary>
internal static class Holdings
{
    public static IReadOnlySet<string> Of(object root)
    {
        HashSet<string> texts = [];
        HashSet<object> known = new(ReferenceEqualityComparer.Instance);
        Stack<object?> open = new([root]);
        while (open.TryPop(out var next))
        {
            if (next is string text)
            {
                texts.Add(text);
            }
            else if (next is not null && known.Add(next))
            {
                foreach (var held in HeldBy(next))
                {
                    open.Push(held);
                }
            }
        }

        return texts;
    }

    private static IEnumerable<object?> HeldBy(object holder) => holder switch
    {
        MulticastDelegate handlers => handlers.GetInvocationList().Select(handler => handler.Target),
        IEnumerable many => many.Cast<object?>(),
        _ => Ours(holder.GetType()).SelectMany(type => type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Select(field => field.GetValue(holder)),
    };

    private static IEnumerable<Type> Ours(Type type)
    {
        for (var each = type; each is not null; each = each.BaseType)
        {
            if (each.Assembly.GetName().Name!.StartsWith("Otomasyon.", StringComparison.Ordinal))
            {
                yield return each;
            }
        }
    }
}
