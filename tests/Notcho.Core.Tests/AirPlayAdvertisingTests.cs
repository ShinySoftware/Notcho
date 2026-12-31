using Microsoft.Extensions.Logging;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>When the receiver may be offered to devices, and what it offers, by what the head can show.</summary>
public class AirPlayAdvertisingTests
{
    [Fact]
    public void AHeadLackingADecoder_IsNotAdvertised()
    {
        Assert.True(AirPlayService.MayAdvertise(true, true, new Display(null, true)));
        Assert.False(AirPlayService.MayAdvertise(true, true, new Display("Install the decoders.", true)));
        Assert.False(AirPlayService.MayAdvertise(false, true, new Display(null, true)));
        Assert.False(AirPlayService.MayAdvertise(true, false, new Display(null, true)));
        Assert.False(AirPlayService.MayAdvertise(true, true, null));
    }

    [Fact]
    public void H265_OnlyAbove1080pWhereItCanBeDecoded()
    {
        Assert.True(AirPlayService.OffersH265(2160, new Display(null, true)));
        Assert.False(AirPlayService.OffersH265(2160, new Display(null, false)));
        Assert.False(AirPlayService.OffersH265(1080, new Display(null, true)));
    }

    sealed class Display(string? missing, bool h265) : IAirPlayDisplay
    {
        public IAirPlayWindow Open(string title, ILogger logger) => throw new NotSupportedException();

        public string? Missing => missing;

        public bool CanShowH265 => h265;
    }
}
