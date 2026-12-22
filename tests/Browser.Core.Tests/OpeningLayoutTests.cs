using Browser.Core;

namespace Browser.Core.Tests;

public sealed class OpeningLayoutTests
{
    [Fact]
    public void First_window_is_centered_on_a_large_screen_like_the_reference()
    {
        var (x, y, width, height) = OpeningLayout.Window(0, 0, 2560, 1400, 1);
        Assert.Equal((1818, 952), (width, height));
        Assert.Equal((371, 224), (x, y));
    }

    [Fact]
    public void Small_screens_keep_room_for_the_setup_steps_without_filling_the_desktop()
    {
        var (x, y, width, height) = OpeningLayout.Window(0, 0, 1366, 736, 1);
        Assert.Equal((1000, 662), (width, height)); // 680 demandés, bornés à 90 % de la hauteur
        Assert.Equal((183, 37), (x, y));
    }

    [Theory]
    [InlineData(1.25)]
    [InlineData(2)]
    public void Scaled_and_secondary_screens_stay_inside_their_work_area(double scale)
    {
        var (x, y, width, height) = OpeningLayout.Window(-1920, 40, 1920, 1000, scale);
        Assert.InRange(width, 1, 1728);
        Assert.InRange(height, 1, 900);
        Assert.True(x >= -1920 && x + width <= 0 && y >= 40 && y + height <= 1040);
    }
}
