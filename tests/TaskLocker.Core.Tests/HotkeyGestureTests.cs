using TaskLocker.Core.Models;

namespace TaskLocker.Core.Tests;

public class HotkeyGestureTests
{
    [Theory]
    [InlineData("Ctrl+Alt+X", HotkeyModifiers.Control | HotkeyModifiers.Alt, 'X')]
    [InlineData("ctrl + shift + l", HotkeyModifiers.Control | HotkeyModifiers.Shift, 'L')]
    [InlineData("Win+Alt+5", HotkeyModifiers.Win | HotkeyModifiers.Alt, '5')]
    [InlineData("Ctrl+F9", HotkeyModifiers.Control, 0x78)]
    public void TryParse_ValidGestures(string text, HotkeyModifiers modifiers, int vk)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var gesture));
        Assert.Equal(modifiers, gesture.Modifiers);
        Assert.Equal(vk, gesture.VirtualKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("X")]              // thiếu phím bổ trợ
    [InlineData("Ctrl+Alt")]       // thiếu phím chính
    [InlineData("Ctrl+X+Y")]       // hai phím chính
    [InlineData("Ctrl+F25")]
    [InlineData("Ctrl+Enter")]     // phím không hỗ trợ
    public void TryParse_InvalidGestures(string text)
    {
        Assert.False(HotkeyGesture.TryParse(text, out _));
    }

    [Fact]
    public void ToString_IsCanonicalAndRoundTrips()
    {
        Assert.True(HotkeyGesture.TryParse("alt+ctrl+x", out var gesture));
        Assert.Equal("Ctrl+Alt+X", gesture.ToString());
        Assert.True(HotkeyGesture.TryParse(gesture.ToString(), out var again));
        Assert.Equal(gesture, again);
    }
}
