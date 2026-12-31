using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;

namespace CouchDebrief.Tests;

/// <summary>The AI provider pills in Settings: presets fill the endpoint and model, and a key from another provider is caught.</summary>
public class SettingsProviderTests
{
    const string GeminiUrl = "https://generativelanguage.googleapis.com/v1beta/openai";
    const string GeminiKey = "AIza-test-key-not-real-0000000000";
    static readonly Settings SavedOpenAi = new() { AiBaseUrl = "https://api.openai.com/v1", AiModel = "gpt-6-luna", AiKeyProtected = "x" };

    [Fact]
    public void A_fresh_install_picks_nothing_and_a_preset_fills_endpoint_and_model()
    {
        var vm = new SettingsViewModel(new Settings());
        Assert.Null(vm.Provider);
        Assert.True(vm.NoProvider);

        vm.IsAnthropic = true;
        Assert.Equal(("https://api.anthropic.com/v1", "claude-haiku-5-5"), (vm.AiBaseUrl, vm.AiModel));
        vm.AiModel = "claude-sonnet-5-5";
        vm.IsGemini = true; // a model typed for another provider is replaced
        Assert.Equal((GeminiUrl, "gemini-3.5-flash-lite"), (vm.AiBaseUrl, vm.AiModel));
        vm.IsOpenAi = true;
        Assert.Equal(("https://api.openai.com/v1", "gpt-6-luna"), (vm.AiBaseUrl, vm.AiModel));
        Assert.Equal(AiProvider.OpenAi, vm.Provider);
    }

    [Fact]
    public void A_fresh_install_saved_with_nothing_picked_keeps_the_stats_only_setup()
    {
        var vm = new SettingsViewModel(new Settings());
        Settings? saved = null;
        vm.Saved += s => saved = s;
        vm.SaveCommand.Execute(null);
        Assert.Equal((AiProvider.OpenRouterUrl, "", null), (saved?.AiBaseUrl, saved?.AiModel, saved?.AiKeyProtected));
    }

    [Fact]
    public void The_preset_comes_from_the_saved_endpoint_and_keeps_the_saved_model()
    {
        var vm = new SettingsViewModel(SavedOpenAi with { AiModel = "gpt-6.1-terra" });
        Assert.Equal(AiProvider.OpenAi, vm.Provider);
        Assert.Equal("gpt-6.1-terra", vm.AiModel);
        Assert.Equal(AiProvider.Gemini, new SettingsViewModel(new Settings { AiBaseUrl = GeminiUrl + "/", AiModel = "m" }).Provider);
    }

    [Fact]
    public void Custom_comes_back_to_the_saved_endpoint_and_model()
    {
        var vm = new SettingsViewModel(new Settings { AiBaseUrl = "http://localhost:1234/v1", AiModel = "qwen3", AiKeyProtected = "x" });
        Assert.Equal(AiProvider.Custom, vm.Provider);
        vm.IsOpenAi = true;
        vm.IsCustom = true;
        Assert.Equal(("http://localhost:1234/v1", "qwen3"), (vm.AiBaseUrl, vm.AiModel));

        vm.AiModel = "llama4"; // typed under Custom, then a look at another preset: still there
        vm.IsGemini = true;
        vm.IsCustom = true;
        Assert.Equal("llama4", vm.AiModel);

        var fresh = new SettingsViewModel(new Settings()) { IsCustom = true };
        Assert.Equal((AiProvider.OpenRouterUrl, ""), (fresh.AiBaseUrl, fresh.AiModel));
    }

    /// <summary>Regression: coming back from a look at another provider or a plan put the preset in the place of the player's own model, and Save kept it.</summary>
    [Theory, InlineData("OpenAI"), InlineData("Anthropic"), InlineData("Gemini")]
    public void The_saved_provider_comes_back_with_its_own_model(string name)
    {
        var all = new[] { AiProvider.OpenAi, AiProvider.Anthropic, AiProvider.Gemini };
        var mine = all.Single(p => p.Name == name);
        var start = new Settings
        {
            AiBaseUrl = mine.BaseUrl, AiModel = "my-own-model", AiKeyProtected = "x", ChatGptTokenProtected = "x", ChatGptEmail = "mika@example.com", ChatGptPlanUsage = true,
            CopilotTokenProtected = "x", CopilotLogin = "example-player",
        };
        Settings SaveOn(Settings from, params AiProvider[] picks)
        {
            var vm = new SettingsViewModel(from);
            Settings? saved = null;
            vm.Saved += s => saved = s;
            foreach (var p in picks)
            {
                vm.Provider = p;
                if (all.Contains(p)) Assert.Equal((p.BaseUrl, p == mine ? "my-own-model" : p.Model), (vm.AiBaseUrl, vm.AiModel)); // another one still gets its preset
            }
            vm.SaveCommand.Execute(null);
            Assert.Null(vm.Error);
            return saved!;
        }
        foreach (var other in new[] { AiProvider.OpenAi, AiProvider.Anthropic, AiProvider.Gemini, AiProvider.Custom, AiProvider.ChatGpt, AiProvider.Copilot }.Where(p => p != mine))
        {
            var back = SaveOn(start, other, mine); // in one window
            Assert.Equal((mine.BaseUrl, "my-own-model", "x"), (back.AiBaseUrl, back.AiModel, back.AiKeyProtected));
        }
        foreach (var plan in new[] { AiProvider.ChatGpt, AiProvider.Copilot })
        {
            var back = SaveOn(SaveOn(start, plan), mine); // the plan saved, Settings opened again
            Assert.Equal((mine.BaseUrl, "my-own-model", "x", false, false), (back.AiBaseUrl, back.AiModel, back.AiKeyProtected, back.UseChatGpt, back.UseCopilot));
        }
    }

    [Fact]
    public void A_saved_key_from_another_provider_blocks_save_until_switching_back()
    {
        var vm = new SettingsViewModel(SavedOpenAi);
        var saves = 0;
        vm.Saved += _ => saves++;

        vm.IsGemini = true;
        Assert.Equal("Your saved key is for OpenAI. Paste a Gemini key.", vm.KeyWarning);
        vm.SaveCommand.Execute(null);
        Assert.Equal(0, saves);
        Assert.Equal("Paste a Gemini key, or switch back to OpenAI.", vm.Error);

        vm.IsOpenAi = true;
        Assert.Null(vm.KeyWarning);
        Assert.Null(vm.Error);
        vm.SaveCommand.Execute(null);
        Assert.Equal(1, saves);
    }

    public static TheoryData<string, string, string?> Looks()
    {
        var all = new TheoryData<string, string, string?>();
        foreach (var plan in new[] { "ChatGPT", "Copilot" })
            foreach (var look in new[] { "OpenAI", "Anthropic", "Gemini", "Custom", "all" })
                foreach (var typed in new[] { null, "sk-ant-api03-typed" })
                    all.Add(look, plan, typed);
        return all;
    }

    /// <summary>Regression: a look at other providers before picking a plan saved their endpoint and model beside a key that isn't theirs,
    /// so the key could go to the wrong company later. Under a plan, endpoint, model and key stay as saved.</summary>
    [Theory, MemberData(nameof(Looks))]
    public void A_look_around_before_a_plan_keeps_the_key_with_its_endpoint(string look, string plan, string? typed)
    {
        foreach (var start in new[] { SavedOpenAi, new Settings { AiBaseUrl = "http://localhost:1234/v1", AiModel = "qwen3", AiKeyProtected = "x" }, new Settings() })
        {
            var vm = new SettingsViewModel(start with { ChatGptTokenProtected = "x", ChatGptEmail = "mika@example.com", ChatGptPlanUsage = true, CopilotTokenProtected = "x", CopilotLogin = "example-player" });
            Settings? saved = null;
            vm.Saved += s => saved = s;
            var picks = new (string Name, Action Pick)[]
            {
                ("OpenAI", () => vm.IsOpenAi = true), ("Anthropic", () => vm.IsAnthropic = true), ("Gemini", () => vm.IsGemini = true), ("Custom", () => vm.IsCustom = true),
            };
            foreach (var (name, pick) in picks)
                if (look == name || look == "all") { pick(); if (typed is not null && vm.NewApiKey.Length == 0) vm.NewApiKey = typed; }
            if (plan == "ChatGPT") vm.IsChatGptProvider = true; else vm.IsCopilotProvider = true;
            vm.SaveCommand.Execute(null);
            Assert.Null(vm.Error);
            Assert.Equal((plan == "ChatGPT", plan == "Copilot"), (saved!.UseChatGpt, saved.UseCopilot));
            Assert.Equal((start.AiBaseUrl, start.AiModel, start.AiKeyProtected), (saved.AiBaseUrl, saved.AiModel, saved.AiKeyProtected));
        }
    }

    [Fact]
    public void Forgetting_the_other_providers_key_lets_save_through()
    {
        var vm = new SettingsViewModel(SavedOpenAi) { IsAnthropic = true };
        Assert.NotNull(vm.KeyWarning);
        vm.ForgetKeyCommand.Execute(null);
        Assert.Null(vm.KeyWarning);
        Settings? saved = null;
        vm.Saved += s => saved = s;
        vm.SaveCommand.Execute(null);
        Assert.Equal(("https://api.anthropic.com/v1", null), (saved?.AiBaseUrl, saved?.AiKeyProtected));
    }

    [Fact]
    public void A_typed_key_that_looks_like_another_providers_only_warns()
    {
        var vm = new SettingsViewModel(new Settings()) { IsAnthropic = true, NewApiKey = GeminiKey };
        Assert.Equal("That looks like a Gemini key, not an Anthropic one.", vm.KeyWarning);
        Assert.False(vm.ShowKeyHint);
        vm.NewApiKey = "sk-ant-api03-abc";
        Assert.Null(vm.KeyWarning);

        vm.NewApiKey = GeminiKey;
        Settings? saved = null;
        vm.Saved += s => saved = s;
        vm.SaveCommand.Execute(null);
        Assert.NotNull(saved?.AiKeyProtected); // a hint, never a block
    }

    [Theory]
    [InlineData("sk-ant-api03-x", "Anthropic")]
    [InlineData("AIzaSy-x", "Gemini")]
    [InlineData("sk-proj-x", "OpenAI")]
    [InlineData("sk-or-v1-x", "Custom")] // OpenRouter
    [InlineData("my-gateway-token", null)]
    public void The_key_prefix_names_its_provider(string key, string? provider) => Assert.Equal(provider, AiProvider.FromKey(key)?.Name);

    [Theory]
    [InlineData("Gemini", "https://aistudio.google.com/apikey", "Get a free AI Studio key")]
    [InlineData("Anthropic", "https://platform.claude.com/keys/api-keys", "Get a Claude key")]
    [InlineData("OpenAI", "https://platform.openai.com/api-keys", "Get an OpenAI key")]
    public void The_key_link_opens_the_providers_key_page(string provider, string page, string link)
    {
        var opened = new List<string>();
        var vm = new SettingsViewModel(new Settings()) { OpenUrl = opened.Add };
        vm.Provider = AiProvider.FromUrl(provider switch { "Gemini" => GeminiUrl, "Anthropic" => "https://api.anthropic.com/v1", _ => "https://api.openai.com/v1" });
        Assert.Equal(link, vm.KeyLink);
        vm.OpenKeyPageCommand.Execute(null);
        Assert.Equal([page], opened);
    }

    [Fact]
    public void Custom_has_no_key_link()
    {
        var opened = new List<string>();
        var vm = new SettingsViewModel(new Settings()) { OpenUrl = opened.Add, IsCustom = true };
        Assert.False(vm.IsNamed);
        vm.OpenKeyPageCommand.Execute(null);
        Assert.Empty(opened);
    }
}
