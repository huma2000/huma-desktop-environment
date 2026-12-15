using QuickSettings.Services;

namespace QuickSettings.Tests;

/// <summary>v0.36: Night light switched through the state Windows' Settings keeps. Never written here.</summary>
public class NightLightTests
{
    // Night light off, as Windows 11 (build 29716) wrote it.
    private static readonly byte[] Off = Convert.FromHexString("434201000A0201002A06B2E6D0D0062A2B0E1043420100C614DFC4C3D4A187BBEE0100000000");

    [Fact]
    public void The_state_Windows_wrote_is_read_as_off() => Assert.False(NightLight.IsOn(Off));

    [Fact]
    public void Switched_on_it_gains_the_on_field_its_length_and_the_time()
    {
        var on = NightLight.With(Off, true, 1_800_000_000)!;
        Assert.True(NightLight.IsOn(on));
        Assert.Equal(Off.Length + 2 + NightLight.Leb128(1_800_000_000).Length - 5, on.Length);
        var inner = Array.IndexOf(on, (byte)0x0E) + 1; // after 2A 2B 0E: the inner record's length
        Assert.Equal(0x12, on[inner]);
        Assert.Equal(NightLight.Leb128(1_800_000_000), on.AsSpan(10, NightLight.Leb128(1_800_000_000).Length).ToArray());
    }

    [Fact]
    public void Switched_off_again_it_is_as_Windows_wrote_it_but_for_the_time()
    {
        var time = 1_733_000_000L;
        var back = NightLight.With(NightLight.With(Off, true, time)!, false, time)!;
        Assert.False(NightLight.IsOn(back));
        var expected = (byte[])Off.Clone();
        NightLight.Leb128(time).CopyTo(expected, 10);
        Assert.Equal(expected, back);
    }

    [Fact]
    public void The_time_is_LEB128()
    {
        Assert.Equal(new byte[] { 0xB2, 0xE6, 0xD0, 0xD0, 0x06 }, NightLight.Leb128(0x32 | 0x66L << 7 | 0x50L << 14 | 0x50L << 21 | 6L << 28));
        Assert.Equal(new byte[] { 0x7F }, NightLight.Leb128(127));
        Assert.Equal(new byte[] { 0x80, 0x01 }, NightLight.Leb128(128));
    }

    [Theory]
    [InlineData("")]
    [InlineData("43420100")]
    [InlineData("000000000A0201002A06B2E6D0D0062A2B0E1043420100C614DFC4C3D4A187BBEE0100000000")] // not its header
    [InlineData("434201000A0201002A06B2E6D0D0062A2B0F1043420100C614DFC4C3D4A187BBEE0100000000")] // another record
    public void A_state_in_another_shape_is_left_alone(string hex)
    {
        var data = Convert.FromHexString(hex);
        Assert.Null(NightLight.IsOn(data));
        Assert.Null(NightLight.With(data, true, 1));
    }
}
