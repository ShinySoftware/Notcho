using System.Diagnostics.CodeAnalysis;
using Notcho.Chips;

namespace Notcho.Chips
{
    /// <summary>
    /// One feature of Notcho: its tab, settings, deck actions and background work. Made once, before the container is
    /// built, only to describe itself; everything that runs is resolved from the container.
    /// </summary>
    public abstract class NotchoChip
    {
        /// <summary>Stored in settings, layouts and backups: never renamed. Lower case, e.g. "weather".</summary>
        public abstract string Id { get; }

        public abstract void Configure(ChipBuilder chip);
    }
}

namespace Notcho
{
    public static class ChipHosting
    {
        /// <summary>
        /// Adds a chip. The strip and All tabs list chips in the order they're added, unless the user has moved them.
        /// </summary>
        public static MauiAppBuilder AddNotchoChip<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] TChip>(this MauiAppBuilder builder)
            where TChip : NotchoChip, new()
        {
            builder.Services.AddNotchoChip(new TChip());
            return builder;
        }

        /// <summary>For tests and hosts without a <see cref="MauiAppBuilder"/>.</summary>
        public static IServiceCollection AddNotchoChip(this IServiceCollection services, NotchoChip chip)
        {
            var order = services.Count(s => s.ServiceType == typeof(ChipDescriptor));
            var builder = new ChipBuilder(chip.Id, services);
            chip.Configure(builder);
            services.AddSingleton(builder.Build(order));
            return services;
        }
    }
}
