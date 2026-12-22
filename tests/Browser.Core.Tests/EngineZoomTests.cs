using System.Text.Json.Nodes;
using Browser.Core;

namespace Browser.Core.Tests;

public class EngineZoomTests
{
    [Fact]
    public void Pages_start_at_the_profile_zoom()
    {
        var seeded = JsonNode.Parse(EngineZoom.Seed("{}", 1.44)!)!;
        Assert.Equal(2, seeded["partition"]!["default_zoom_level"]!["x"]!.GetValue<double>(), 9); // 1,2² = 1,44
    }

    [Fact]
    public void Everything_else_in_the_profile_is_kept()
    {
        var seeded = EngineZoom.Seed("""{"extensions":{"a":[1,"é"]},"big":13380000000000001,"partition":{"other":true}}""", 1.25)!;
        Assert.Contains("13380000000000001", seeded);
        var root = JsonNode.Parse(seeded)!;
        Assert.Equal("é", root["extensions"]!["a"]![1]!.GetValue<string>());
        Assert.True(root["partition"]!["other"]!.GetValue<bool>());
    }

    [Fact]
    public void Coming_back_to_100_percent_is_written_too()
    {
        var seeded = JsonNode.Parse(EngineZoom.Seed(EngineZoom.Seed("{}", 1.25)!, 1)!)!;
        Assert.Equal(0, seeded["partition"]!["default_zoom_level"]!["x"]!.GetValue<double>());
    }

    [Fact]
    public void Nothing_is_written_when_the_profile_is_already_right()
    {
        Assert.Null(EngineZoom.Seed("""{"extensions":{}}""", 1));
        Assert.Null(EngineZoom.Seed(EngineZoom.Seed("{}", 1.25)!, 1.25));
    }

    [Theory, InlineData(""), InlineData("{"), InlineData("[]")]
    public void An_unreadable_profile_is_left_alone(string preferences) => Assert.Null(EngineZoom.Seed(preferences, 1.25));

    [Fact]
    public void Only_page_profiles_are_seeded()
    {
        var root = Directory.CreateTempSubdirectory("sol-zoom-").FullName;
        try
        {
            foreach (var name in new[] { "Default", "WV2Profile_sol-abc", "WV2Profile_solinterface" })
            {
                Directory.CreateDirectory(Path.Combine(root, name));
                File.WriteAllText(Path.Combine(root, name, "Preferences"), "{}");
            }
            EngineZoom.SeedProfiles(root, 1.25);
            Assert.Contains("default_zoom_level", File.ReadAllText(Path.Combine(root, "Default", "Preferences")));
            Assert.Contains("default_zoom_level", File.ReadAllText(Path.Combine(root, "WV2Profile_sol-abc", "Preferences")));
            Assert.Equal("{}", File.ReadAllText(Path.Combine(root, "WV2Profile_solinterface", "Preferences")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void A_new_profile_starts_at_the_right_zoom_too()
    {
        var root = Directory.CreateTempSubdirectory("sol-zoom-").FullName;
        try
        {
            EngineZoom.SeedProfile(Path.Combine(root, "Default"), 1.25);
            Assert.Contains("default_zoom_level", File.ReadAllText(Path.Combine(root, "Default", "Preferences")));
            EngineZoom.SeedProfile(Path.Combine(root, "Autre"), 1);
            Assert.False(Directory.Exists(Path.Combine(root, "Autre")));
        }
        finally { Directory.Delete(root, true); }
    }
}
