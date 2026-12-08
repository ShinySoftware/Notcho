namespace Notcho.AirPlay.Tests;

public class BinaryPlistTests
{
    [Fact]
    public void RoundTrips()
    {
        var plist = new Dictionary<string, object>
        {
            ["name"] = "Notcho",
            ["unicode"] = "Allan’s iPhone",
            ["small"] = 7,
            ["big"] = 0x1E5A7FFEE6L,
            ["negative"] = -20,
            ["real"] = 1.0 / 60,
            ["on"] = true,
            ["off"] = false,
            ["data"] = new byte[] { 1, 2, 3 },
            ["long"] = new string('x', 300),
            ["list"] = new List<object> { 1, "two", new Dictionary<string, object> { ["three"] = 3 } }
        };

        var read = (Dictionary<string, object>)BinaryPlist.Read(BinaryPlist.Write(plist));

        Assert.Equal("Notcho", read["name"]);
        Assert.Equal("Allan’s iPhone", read["unicode"]);
        Assert.Equal(7L, read["small"]);
        Assert.Equal(0x1E5A7FFEE6L, read["big"]);
        Assert.Equal(-20L, read["negative"]);
        Assert.Equal(1.0 / 60, (double)read["real"], 12);
        Assert.Equal(true, read["on"]);
        Assert.Equal(false, read["off"]);
        Assert.Equal(new byte[] { 1, 2, 3 }, read["data"]);
        Assert.Equal(300, ((string)read["long"]).Length);
        var list = (List<object>)read["list"];
        Assert.Equal(3L, ((Dictionary<string, object>)list[2])["three"]);
    }

    [Fact]
    public void ManyObjectsUseWiderReferences()
    {
        var items = Enumerable.Range(0, 400).Select(i => (object)$"item {i}").ToList();
        var read = (List<object>)BinaryPlist.Read(BinaryPlist.Write(items));
        Assert.Equal("item 399", read[399]);
    }

    [Fact]
    public void InfoReplyIsReadable()
    {
        var identity = AirPlayIdentity.Create();
        var info = (Dictionary<string, object>)BinaryPlist.Read(BinaryPlist.Write(AirPlayRecords.Info(identity, "Notcho", new AirPlayOptions { Name = "Notcho" })));
        Assert.Equal(identity.DeviceId, info["deviceID"]);
        Assert.Equal(identity.PublicKey, info["pk"]);
        Assert.Equal(AirPlayRecords.Features, info["features"]);
    }

    [Fact]
    public void RejectsWhatIsNotAPlist() => Assert.Throws<FormatException>(() => BinaryPlist.Read("not a plist at all, not a plist at all"u8));

    [Fact]
    public void RejectsACountTheDataCannotHold()
    {
        // A dictionary claiming two billion entries in a few bytes: refused before anything is made that size.
        byte[] plist = [.. "bplist00"u8, 0xDF, 0x12, 0x7F, 0xFF, 0xFF, 0xFF, 0x08, 0, 0, 0, 0, 0, 0, 1, 1, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 14];
        Assert.Throws<FormatException>(() => BinaryPlist.Read(plist));
    }
}
