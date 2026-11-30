namespace Artefactus.Core.Tests;

/// <summary>The texts of a card as the author gives them: what fits a card passes, the rest is refused with a way out.</summary>
public class CardCopyTests
{
    const string Good = "Compares four payment services for the site. Shows the fees on $1.20, $5 and $29 and a plan of steps.";
    const string OneSentence = "Compares four payment services for the site and shows the fees on small and large payments in one table";
    const string FourSentences = "Compares four payment services. Shows the fees. Explains the taxes in plain words. Ends with a plan of steps.";
    const string TooLong = "Compares four payment services for the site. Shows the fees on $1.20, $5 and $29 and a plan of steps. And then it goes on and on about every detail of the matter for far too long.";

    [Theory]
    [InlineData("", 0)]
    [InlineData("One sentence only.", 1)]
    [InlineData("No full stop at the end", 1)]
    [InlineData("First. Second.", 2)]
    [InlineData("First! Second? Third...", 3)]
    [InlineData("Fees on $1.20, $5 and $29. Taxes in plain words", 2)]
    [InlineData("Made on 27.11.2026 with v1.2 of the tool. Data by CoinGecko.", 2)]
    [InlineData("Prices, volumes etc. are per day. Updated daily.", 2)]
    [InlineData("He said \"stop.\" Then he left.", 2)]
    [InlineData("\u0421\u0440\u0430\u0432\u043D\u0435\u043D\u0438\u0435 \u0441\u0435\u0440\u0432\u0438\u0441\u043E\u0432. \u041A\u043E\u043C\u0438\u0441\u0441\u0438\u0438 \u0438 \u043D\u0430\u043B\u043E\u0433\u0438 \u043F\u0440\u043E\u0441\u0442\u044B\u043C\u0438 \u0441\u043B\u043E\u0432\u0430\u043C\u0438.", 2)]
    [InlineData("\u0427\u0442\u043E \u0432\u043D\u0443\u0442\u0440\u0438? \u0422\u0430\u0431\u043B\u0438\u0446\u0430 \u0438 \u043F\u043B\u0430\u043D. \u0414\u0430\u043D\u043D\u044B\u0435 \u0437\u0430 \u0433\u043E\u0434\u2026", 3)]
    [InlineData("\u8FD9\u662F\u7B2C\u4E00\u53E5\u3002\u8FD9\u662F\u7B2C\u4E8C\u53E5\u3002", 2)]
    public void Sentences_are_counted_as_a_reader_counts_them(string text, int expected) =>
        Assert.Equal(expected, CardCopy.Sentences(text));

    [Theory]
    [InlineData("Payments", "Payments")]
    [InlineData("  Crypto   prices ", "Crypto prices")]
    [InlineData("AI", "AI")]
    [InlineData("Top-10\ncrypto", "Top-10 crypto")]
    [InlineData("\u041E\u043F\u043B\u0430\u0442\u0430", "\u041E\u043F\u043B\u0430\u0442\u0430")]
    public void A_headline_of_one_or_two_words_that_fit_the_card_passes(string given, string stored) =>
        Assert.Equal(stored, CardCopy.Headline(given));

    [Theory]
    [InlineData("", "empty")]
    [InlineData("   ", "empty")]
    [InlineData("A", "1 characters")]
    [InlineData("How to connect", "3 words")]
    [InlineData("Internationalisation", "20 characters")]
    [InlineData("\u041A\u0440\u0438\u043F\u0442\u043E \u0432\u0430\u043B\u044E\u0442\u044B \u0433\u043E\u0434\u0430", "3 words")]
    public void A_headline_the_card_would_cut_is_refused_with_a_way_out(string given, string says)
    {
        var refusal = Assert.Throws<ArtefactusException>(() => CardCopy.Headline(given));
        Assert.Equal(ArtefactusException.InvalidArgument, refusal.Code);
        Assert.Contains(says, refusal.Message, StringComparison.Ordinal);
        Assert.Contains("1-2 words", refusal.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void A_description_of_two_or_three_sentences_that_fill_the_card_passes()
    {
        Assert.Equal(Good, CardCopy.Description("  " + Good.Replace(". ", ".\n", StringComparison.Ordinal) + " "));
        Assert.InRange(Good.Length, CardCopy.MinDescription, CardCopy.MaxDescription);
        Assert.Equal(2, CardCopy.Sentences(Good));
    }

    [Theory]
    [InlineData("", "empty")]
    [InlineData("Too short. Really.", "18 characters")]
    [InlineData(TooLong, "characters")]
    [InlineData(OneSentence, "1 sentence;")]
    [InlineData(FourSentences, "4 sentences")]
    public void A_description_the_card_would_cut_or_leave_half_empty_is_refused(string given, string says)
    {
        var refusal = Assert.Throws<ArtefactusException>(() => CardCopy.Description(given));
        Assert.Equal(ArtefactusException.InvalidArgument, refusal.Code);
        Assert.Contains(says, refusal.Message, StringComparison.Ordinal);
        Assert.Contains("90-160", refusal.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_big_word_is_stored_found_changed_and_taken_away()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.Store.CreateAsync(new CreateArtifactRequest("How to connect payments on example.org", Headline: " Billing ",
            Files: [new ArtifactFile("index.html", Html.Page("p"), null)]));
        var plain = await h.PublishedAsync(Html.Page("plain"));

        Assert.Equal("Billing", (await h.Store.GetAsync(created.Id))!.Summary.Headline);
        Assert.Null((await h.Store.GetAsync(plain.Id))!.Summary.Headline);
        Assert.Equal([created.Id], (await h.Store.ListAsync(new ArtifactQuery(Text: "bILLing"))).Items.Select(i => i.Id));
        Assert.Equal("Billing", (await h.Store.ListAsync(new ArtifactQuery(Text: "billing"))).Items.Single().Headline);

        await h.Store.UpdateAsync(new UpdateArtifactRequest(created.Id, Headline: "Checkout"));
        Assert.Equal("Checkout", (await h.Store.GetAsync(created.Id))!.Summary.Headline);
        Assert.Contains(h.EventsOf(ArtifactChangeKind.MetadataChanged), e => e.Id == created.Id);

        // Another change leaves the word alone.
        await h.Store.UpdateAsync(new UpdateArtifactRequest(created.Id, Title: "Renamed"));
        Assert.Equal("Checkout", (await h.Store.GetAsync(created.Id))!.Summary.Headline);

        // An empty one takes it away: the card falls back to a word from the title.
        await h.Store.UpdateAsync(new UpdateArtifactRequest(created.Id, Headline: ""));
        Assert.Null((await h.Store.GetAsync(created.Id))!.Summary.Headline);

        var refused = await Assert.ThrowsAsync<ArtefactusException>(() =>
            h.Store.CreateAsync(new CreateArtifactRequest("x", Headline: "three words here")));
        Assert.Equal(ArtefactusException.InvalidArgument, refused.Code);
        await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.UpdateAsync(new UpdateArtifactRequest(plain.Id, Headline: "W")));
        Assert.Equal(2, (await h.Store.ListAsync(new ArtifactQuery())).Items.Count);
    }

    [Fact]
    public async Task The_big_word_is_part_of_a_repeated_create_and_survives_an_import_and_a_restart()
    {
        await using var h = await StoreHarness.OpenAsync();
        var id = Ulid.New().ToString();
        var request = new CreateArtifactRequest("Retry", Id: id, Headline: "Retry", Files: [new ArtifactFile("index.html", Html.Page("r"), null)]);
        await h.Store.CreateAsync(request);
        Assert.Equal(id, (await h.Store.CreateAsync(request)).Id);
        var clash = await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.CreateAsync(request with { Headline = "Other" }));
        Assert.Equal(ArtefactusException.Conflict, clash.Code);

        var source = Path.Combine(h.Root.Outside("in"), "page.html");
        File.WriteAllText(source, Html.Page("Imported page"));
        var imported = await h.Store.ImportAsync(source, new CreateArtifactRequest("", Headline: "Import"));

        await h.ReopenAsync();
        Assert.Equal("Retry", (await h.Store.GetAsync(id))!.Summary.Headline);
        Assert.Equal("Import", (await h.Store.GetAsync(imported.Id))!.Summary.Headline);
    }
}
