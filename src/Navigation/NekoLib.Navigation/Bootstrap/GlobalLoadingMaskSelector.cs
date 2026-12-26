using System;
using System.Collections.Generic;
using System.Linq;
using NekoLib.Navigation.Contracts.Pages;
using NekoLib.Navigation.Metadata;

namespace NekoLib.Navigation.Bootstrap
{
    internal static class GlobalLoadingMaskSelector
    {
        // A registry can be shared across hosts. Neither the choice nor an instance lives in it.
        internal static Type? Select(IEnumerable<PageDescriptor> descriptors, Type? adapterDefault, Type? requested)
        {
            if (requested != null && requested != adapterDefault)
            {
                if (IsEligible(requested) && descriptors.Any(d => d.PageType == requested))
                    return requested;

                throw new InvalidOperationException(
                    $"Global loading mask '{requested.FullName}' is not a registered concrete " +
                    "IGlobalLoadingMask for this host. Register it before Start or select an available mask.");
            }

            if (requested == null)
            {
                var candidates = descriptors.Select(d => d.PageType)
                    .Where(type => type != adapterDefault && IsEligible(type))
                    .Distinct()
                    .ToArray();

                if (candidates.Length == 1) return candidates[0];
                if (candidates.Length > 1)
                {
                    var names = candidates.Select(type => type.FullName).OrderBy(name => name, StringComparer.Ordinal);
                    throw new InvalidOperationException(
                        $"Multiple global loading masks are registered: {string.Join(", ", names)}. " +
                        "Select one with UseGlobalLoadingMask<TMask>() before Start.");
                }
            }

            if (adapterDefault != null && !IsEligible(adapterDefault))
                throw new InvalidOperationException(
                    $"The adapter default '{adapterDefault.FullName}' must be a concrete IGlobalLoadingMask.");
            return adapterDefault;
        }

        private static bool IsEligible(Type type) =>
            type.IsClass && !type.IsAbstract && !type.ContainsGenericParameters &&
            typeof(IGlobalLoadingMask).IsAssignableFrom(type);
    }
}
