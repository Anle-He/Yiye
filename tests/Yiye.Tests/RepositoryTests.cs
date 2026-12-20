using Yiye.Presentation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Yiye.Data;
using Yiye.Models;

namespace Yiye.Tests;

public sealed class RepositoryTests
{
    [Fact]
    public async Task DeleteWork_ReadOnlyCover_DoesNotReportCommittedDeletionAsFailure()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = new MediaWork { Title = "read-only-cover", Kind = "book" };
        await context.Works.AddWorkAsync(work);
        await context.Experiences.AddExperienceAsync(new MediaExperience
        {
            WorkId = work.Id,
            CompletedOn = new DateOnly(2026, 9, 25)
        });
        var directory = context.Database.GetCoverDirectory(work.Id);
        Directory.CreateDirectory(directory);
        var coverPath = Path.Combine(directory, "cover.jpg");
        await File.WriteAllTextAsync(coverPath, "read-only cleanup fixture");
        File.SetAttributes(coverPath, FileAttributes.ReadOnly);
        try
        {
            await context.Works.DeleteWorkAsync(work.Id);

            Assert.Null(await context.Works.GetWorkAsync(work.Id));
            Assert.Empty(await context.Experiences.GetExperiencesAsync(work.Id));
            Assert.False(Directory.Exists(directory));
            var staged = Assert.Single(Directory.GetDirectories(context.Database.CoversDirectory));
            Assert.StartsWith(directory + ".deleting-", staged);
            Assert.True(File.Exists(Path.Combine(staged, "cover.jpg")));
        }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(context.Database.CoversDirectory, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task DeleteWork_DatabaseFailure_RestoresCoversAndPropagatesError()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = new MediaWork { Title = "failed-deletion", Kind = "book" };
        await context.Works.AddWorkAsync(work);
        var directory = context.Database.GetCoverDirectory(work.Id);
        Directory.CreateDirectory(directory);
        var coverPath = Path.Combine(directory, "cover.jpg");
        await File.WriteAllTextAsync(coverPath, "rollback fixture");
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(context.Database.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TRIGGER reject_delete BEFORE DELETE ON works BEGIN SELECT RAISE(ABORT, 'test failure'); END;";
        command.ExecuteNonQuery();

        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => context.Works.DeleteWorkAsync(work.Id));

        Assert.NotNull(await context.Works.GetWorkAsync(work.Id));
        Assert.Equal("rollback fixture", await File.ReadAllTextAsync(coverPath));
        Assert.Single(Directory.GetDirectories(context.Database.CoversDirectory));
    }

    [Fact]
    public async Task StartupRestoresOnlyAnUnambiguousStagedCoverDirectoryForAnExistingWork()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = new MediaWork { Title = "意外中断", Kind = "book" };
        await context.Works.AddWorkAsync(work);
        var db = context.Database;
        var directory = db.GetCoverDirectory(work.Id);
        var staged = directory + ".deleting-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(staged);
        await File.WriteAllTextAsync(Path.Combine(staged, "original.jpg"), "original");
        var unrelated = db.GetCoverDirectory("deleted") + ".deleting-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(unrelated);
        var conflict = new MediaWork { Id = "conflict", Title = "重复暂存", Kind = "book" };
        await context.Works.AddWorkAsync(conflict);
        var first = db.GetCoverDirectory(conflict.Id) + ".deleting-" + Guid.NewGuid().ToString("N");
        var second = db.GetCoverDirectory("CONFLICT") + ".deleting-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(first);
        Directory.CreateDirectory(second);
        await db.InitializeAsync();
        Assert.Equal("original", await File.ReadAllTextAsync(Path.Combine(directory, "original.jpg")));
        Assert.False(Directory.Exists(staged));
        Assert.False(Directory.Exists(db.GetCoverDirectory("deleted")));
        Assert.True(Directory.Exists(unrelated));
        Assert.False(Directory.Exists(db.GetCoverDirectory(conflict.Id)));
        Assert.True(Directory.Exists(first) && Directory.Exists(second));
        Directory.CreateDirectory(staged);
        await db.InitializeAsync();
        Assert.True(Directory.Exists(staged));
        Assert.Equal("original", await File.ReadAllTextAsync(Path.Combine(directory, "original.jpg")));
    }

    [Fact]
    public async Task MissingWorkCannotReportSuccessfulEditsOrDeleteAnUnrelatedDirectory()
    {
        await using var context = await TempDatabase.CreateAsync();
        var absent = new MediaWork { Title = "缺少作品", Kind = "book" };
        var directory = context.Database.GetCoverDirectory(absent.Id);
        Directory.CreateDirectory(directory);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.Works.UpdateWorkMetadataAsync(absent));
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.Works.DeleteWorkAsync(absent.Id));
        Assert.True(Directory.Exists(directory));
    }

    [Fact]
    public async Task ScreenWork_DoesNotPersistBookAuthor()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = new MediaWork
        {
            Title = "screen-author-test",
            Author = "not-applicable",
            Kind = "screen"
        };

        await context.Works.AddWorkAsync(work);

        var stored = await context.Works.GetWorkAsync(work.Id);
        Assert.NotNull(stored);
        Assert.Null(stored.Author);
    }

    [Fact]
    public async Task WorkMetadataAndCoverLifecycle_PersistsLocalAssets()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = new MediaWork
        {
            Title = "cover-test",
            Subtitle = "original-subtitle",
            Author = "original-author",
            Kind = "book"
        };
        await context.Works.AddWorkAsync(work);

        await context.Works.UpdateWorkMetadataAsync(new MediaWork
        {
            Id = work.Id,
            Title = work.Title,
            Subtitle = "updated-subtitle",
            Author = "updated-author",
            Kind = work.Kind,
            Status = work.Status,
            CreatedAt = work.CreatedAt
        });

        var pixelPng = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
        var firstSource = Path.Combine(context.Root, "first.png");
        var secondSource = Path.Combine(context.Root, "second.png");
        await File.WriteAllBytesAsync(firstSource, pixelPng);
        await File.WriteAllBytesAsync(secondSource, pixelPng);

        await context.Covers.AddCoversAsync(work.Id, [firstSource, secondSource]);
        var covers = await context.Covers.GetCoversAsync(work.Id);
        var storedWork = await context.Works.GetWorkAsync(work.Id);

        Assert.Equal("updated-subtitle", storedWork?.Subtitle);
        Assert.Equal("updated-author", storedWork?.Author);
        Assert.Equal(2, covers.Count);
        Assert.True(new CoverCard(covers[0]).IsPrimary);
        Assert.All(covers, cover => Assert.True(File.Exists(cover.FilePath)));
        Assert.False(string.IsNullOrWhiteSpace(storedWork?.PrimaryCoverPath));

        await context.Experiences.AddExperienceAsync(new MediaExperience
        {
            WorkId = work.Id,
            CompletedOn = new DateOnly(2026, 8, 26)
        });
        var showcaseItem = Assert.Single((await context.Dashboard.GetDashboardShowcaseAsync()).CompletedWorks);
        Assert.Equal(covers[0].FilePath, showcaseItem.PrimaryCoverPath);

        await context.Covers.SetPrimaryCoverAsync(work.Id, covers[1].Id);
        var reordered = await context.Covers.GetCoversAsync(work.Id);
        Assert.Equal(covers[1].Id, reordered[0].Id);

        var deletedPath = reordered[1].FilePath;
        await context.Covers.DeleteCoverAsync(work.Id, reordered[1].Id);
        var remaining = await context.Covers.GetCoversAsync(work.Id);
        Assert.Single(remaining);
        Assert.True(new CoverCard(remaining[0]).IsPrimary);
        Assert.False(File.Exists(deletedPath));

        await context.Works.DeleteWorkAsync(work.Id);
        Assert.Null(await context.Works.GetWorkAsync(work.Id));
        Assert.False(Directory.Exists(context.Database.GetCoverDirectory(work.Id)));
    }

    [Fact]
    public async Task Ratings_AggregateAcrossCompletedExperiencesAndReadHistoricalEntryCount()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = new MediaWork { Title = "aggregate-test", Kind = "book" };
        await context.Works.AddWorkAsync(work);

        var first = new MediaExperience
        {
            WorkId = work.Id,
            StartedOn = new DateOnly(2026, 8, 1),
            CreatedAt = new DateTimeOffset(2026, 8, 28, 10, 0, 0, TimeSpan.Zero)
        };
        await context.Experiences.AddExperienceAsync(first);
        var unfinished = Assert.IsType<MediaWork>(await context.Works.GetWorkAsync(work.Id));
        Assert.Null(unfinished.LatestActivityOn);

        await context.SeedHistoricalProgressAsync(first.Id, new DateOnly(2026, 8, 1));

        await context.Experiences.UpdateExperienceAsync(new MediaExperience
        {
            Id = first.Id,
            WorkId = work.Id,
            StartedOn = first.StartedOn,
            CompletedOn = new DateOnly(2026, 8, 2),
            Allure = 3,
            Immersion = 4,
            Rationality = 4,
            Illumination = 3,
            CreatedAt = first.CreatedAt
        });
        await context.Experiences.AddExperienceAsync(new MediaExperience
        {
            WorkId = work.Id,
            StartedOn = new DateOnly(2026, 8, 5),
            CompletedOn = new DateOnly(2026, 8, 10),
            CreatedAt = new DateTimeOffset(2026, 8, 5, 9, 0, 0, TimeSpan.Zero),
            Allure = 3,
            Immersion = 5,
            Rationality = 5,
            Illumination = 5
        });

        var aggregate = await context.Works.GetWorkAsync(work.Id);
        var history = await context.Experiences.GetExperiencesAsync(work.Id);
        Assert.NotNull(aggregate);
        Assert.Equal(2, aggregate.ExperienceCount);
        Assert.Equal(2, aggregate.RatedExperienceCount);
        Assert.Equal(3.5, aggregate.AggregateRank);
        Assert.Equal(new DateOnly(2026, 8, 10), aggregate.LatestActivityOn);
        Assert.False(aggregate.HasActiveExperience);
        Assert.Equal("completed", aggregate.Status);
        Assert.Equal(2, history.Count);
        Assert.Equal(new DateOnly(2026, 8, 5), history[0].StartedOn);
        Assert.Equal(1, history[1].ProgressEntryCount);
        Assert.Equal(1L, await context.CountHistoricalProgressAsync(first.Id));

        await context.Experiences.DeleteExperienceAsync(first.Id, work.Id);
        Assert.Equal(0L, await context.CountHistoricalProgressAsync(first.Id));
    }

    [Fact]
    public async Task DashboardShowcase_IncludesUnratedCompletionsInDateOrder()
    {
        await using var context = await TempDatabase.CreateAsync();
        var book = new MediaWork { Title = "Book", Kind = "book" };
        var screen = new MediaWork { Title = "Screen", Kind = "screen" };
        var planned = new MediaWork { Title = "Planned", Kind = "book" };
        foreach (var work in new[] { screen, planned, book })
            await context.Works.AddWorkAsync(work);
        await context.Experiences.AddExperienceAsync(new MediaExperience
        {
            WorkId = book.Id, CompletedOn = new DateOnly(2026, 1, 2),
            Allure = 3, Immersion = 5, Rationality = 5, Illumination = 5
        });
        await context.Experiences.AddExperienceAsync(new MediaExperience
        {
            WorkId = screen.Id, CompletedOn = new DateOnly(2026, 1, 6)
        });

        var showcase = await context.Dashboard.GetDashboardShowcaseAsync();

        Assert.Equal([screen.Id, book.Id], showcase.CompletedWorks.Select(work => work.WorkId));
        Assert.Null(showcase.CompletedWorks[0].AggregateRank);
    }

    [Fact]
    public async Task DisplayedWorkRanksShareRoundingWhileAuthorRankUsesTheRawAverage()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = new MediaWork { Title = "Midpoint", Kind = "book", Author = "Author" };
        await context.Works.AddWorkAsync(work);
        foreach (var allure in new[] { 2, 3 })
        {
            await context.Experiences.AddExperienceAsync(new MediaExperience
            {
                WorkId = work.Id, CompletedOn = new DateOnly(2026, 1, allure),
                Allure = allure, Immersion = 5, Rationality = 5, Illumination = 5
            });
        }

        var summary = Assert.IsType<MediaWork>(await context.Works.GetWorkAsync(work.Id));
        var showcase = await context.Dashboard.GetDashboardShowcaseAsync();
        Assert.Equal(3.8, summary.AggregateRank);
        Assert.Equal(summary.AggregateRank, Assert.Single(showcase.CompletedWorks).AggregateRank);
        Assert.Equal(4.8, Assert.Single(showcase.TopAuthors).Score);
    }

    [Fact]
    public async Task EqualMidpointsRoundUpAndShareTheSameTagGrade()
    {
        await using var context = await TempDatabase.CreateAsync();
        var tags = new TagRepository(context.Database);
        // Both (3.4 + 3.9) / 2 and (3.6 + 3.7) / 2 must display 3.7.
        foreach (var (first, second) in new[] { (4, 5), (5, 4) })
        {
            var work = new MediaWork { Title = $"重读 {first}", Kind = "book" };
            await context.Works.AddWorkAsync(work);
            await tags.AttachAsync(work.Id, "同分");
            foreach (var (allure, immersion) in new[] { (2, first), (3, second) })
                await context.Experiences.AddExperienceAsync(new MediaExperience
                {
                    WorkId = work.Id, CompletedOn = new DateOnly(2026, 1, allure),
                    Allure = allure, Immersion = immersion, Rationality = 5, Illumination = 5
                });
        }

        var works = await context.Works.GetWorksAsync();
        Assert.All(works, work => Assert.Equal(3.7, work.AggregateRank));
        var standings = WorkTagStanding.ForTag(Assert.Single(await tags.GetSummariesAsync()).Tag, works);
        Assert.Equal(2, standings.Count);
        Assert.All(standings.Values, standing => Assert.Equal((1, "S"), (standing.Position, standing.Grade)));
    }

    [Fact]
    public async Task AuthorRank_AveragesEachBooksRatingsBeforeGivingBooksEqualWeight()
    {
        await using var context = await TempDatabase.CreateAsync();
        var repeated = new MediaWork { Title = "Repeated book", Author = " Author ", Kind = "book" };
        var single = new MediaWork { Title = "Single book", Author = "Author", Kind = "book" };
        var unrated = new MediaWork { Title = "Unrated book", Author = "Author", Kind = "book" };
        var screen = new MediaWork { Title = "Screen", Author = "Author", Kind = "screen" };
        var anonymous = new MediaWork { Title = "Anonymous", Author = " ", Kind = "book" };
        foreach (var work in new[] { repeated, single, unrated, screen, anonymous })
            await context.Works.AddWorkAsync(work);

        // Older libraries can contain author metadata even on a screen work.
        await using (var connection = await new SqliteConnectionFactory(context.Database).OpenAsync())
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE works SET author = 'Author' WHERE id = $id;";
            command.Parameters.AddWithValue("$id", screen.Id);
            await command.ExecuteNonQueryAsync();
        }
        foreach (var score in new[] { 5, 1, 1 })
            await context.Experiences.AddExperienceAsync(new MediaExperience
            {
                WorkId = repeated.Id, CompletedOn = new DateOnly(2026, 10, 1),
                Allure = score == 5 ? 3 : 1, Immersion = score, Rationality = score, Illumination = score
            });
        await context.Experiences.AddExperienceAsync(new MediaExperience
        {
            WorkId = single.Id, CompletedOn = new DateOnly(2026, 10, 1),
            Allure = 3, Immersion = 4, Rationality = 4, Illumination = 4
        });
        await context.Experiences.AddExperienceAsync(new MediaExperience
        {
            WorkId = repeated.Id, StartedOn = new DateOnly(2026, 9, 1),
            Allure = 3, Immersion = 5, Rationality = 5, Illumination = 5
        });
        foreach (var work in new[] { repeated, unrated })
            await context.Experiences.AddExperienceAsync(new MediaExperience
            {
                WorkId = work.Id, CompletedOn = new DateOnly(2026, 10, 1), Allure = 3
            });
        foreach (var work in new[] { screen, anonymous })
            await context.Experiences.AddExperienceAsync(new MediaExperience
            {
                WorkId = work.Id, CompletedOn = new DateOnly(2026, 10, 1),
                Allure = 3, Immersion = 5, Rationality = 5, Illumination = 5
            });

        var author = Assert.Single((await context.Dashboard.GetDashboardShowcaseAsync()).TopAuthors);
        Assert.Equal("Author", author.Author);
        Assert.Equal(2, author.WorkCount);
        Assert.Equal(4, author.RatingCount);
        // Book means: (3.9 + 0.9 + 0.9) / 3 = 1.9, and 3.3.
        // Equal book weight: (1.9 + 3.3) / 2 / 3.9 * 5 = 3.333..., displayed as 3.3.
        Assert.Equal(3.3, author.Score);
    }

    [Fact]
    public async Task CoverRead_DuringImport_PreservesFilesAcrossRepositoryInstances()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = new MediaWork { Title = "concurrent-cover-test", Kind = "book" };
        await context.Works.AddWorkAsync(work);
        var sourcePath = Path.Combine(context.Root, "source.png");
        await File.WriteAllBytesAsync(sourcePath, Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
        using var sources = new PausingCoverSources(sourcePath);
        var importing = Task.Run(() => context.Covers.AddCoversAsync(work.Id, sources));
        Task<IReadOnlyList<WorkCover>> reading;
        try
        {
            // Pause with the first JPEG on disk but not yet committed to SQLite.
            await sources.FirstCoverStaged.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var otherRepository = new CoverRepository(new Database(context.Database.DatabasePath, pooling: false));
            reading = otherRepository.GetCoversAsync(work.Id);
        }
        finally
        {
            sources.Resume();
        }
        await Task.WhenAll(importing, reading).WaitAsync(TimeSpan.FromSeconds(10));

        var covers = await context.Covers.GetCoversAsync(work.Id);
        Assert.Equal(2, covers.Count);
        Assert.All(covers, cover => Assert.True(File.Exists(cover.FilePath), cover.FilePath));
    }

    [Fact]
    public async Task CoverCleanup_ReconcilesInterruptedDeletionFiles()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = new MediaWork { Title = "cover-reconcile-test", Kind = "book" };
        await context.Works.AddWorkAsync(work);
        var sourcePath = Path.Combine(context.Root, "source.png");
        await File.WriteAllBytesAsync(sourcePath, Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
        await context.Covers.AddCoversAsync(work.Id, [sourcePath]);
        var cover = Assert.Single(await context.Covers.GetCoversAsync(work.Id));
        var stagedPath = cover.FilePath + ".deleting";
        File.Move(cover.FilePath, stagedPath);

        await context.Covers.GetCoversAsync(work.Id);

        Assert.True(File.Exists(cover.FilePath));
        Assert.False(File.Exists(stagedPath));

        var orphanPath = Path.Combine(context.Database.GetCoverDirectory(work.Id), "orphan.png.deleting");
        await File.WriteAllTextAsync(orphanPath, "orphan");
        var abandonedImportPath = Path.Combine(context.Database.GetCoverDirectory(work.Id), "orphan.jpg.adding");
        var uncommittedCoverPath = Path.Combine(context.Database.GetCoverDirectory(work.Id), "orphan.jpg");
        await File.WriteAllTextAsync(abandonedImportPath, "abandoned import");
        await File.WriteAllTextAsync(uncommittedCoverPath, "uncommitted cover");
        await context.Covers.GetCoversAsync(work.Id);
        Assert.False(File.Exists(orphanPath));
        Assert.False(File.Exists(abandonedImportPath));
        Assert.False(File.Exists(uncommittedCoverPath));
    }

    [Theory]
    [InlineData(2400, 1200, 1000, 500, true)]
    [InlineData(1200, 2400, 500, 1000, true)]
    [InlineData(2400, 1200, 1000, 500, false)]
    public async Task CoverImport_NormalizesDimensionsAndPreservesOpaqueOrCompositedColors(
        int sourceWidth,
        int sourceHeight,
        int expectedWidth,
        int expectedHeight,
        bool transparentPng)
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = new MediaWork { Title = "optimized-cover-test", Kind = "book" };
        await context.Works.AddWorkAsync(work);
        var sourcePath = Path.Combine(context.Root, transparentPng ? "source.png" : "source.jpg");
        var channels = transparentPng ? 4 : 3;
        var pixels = new byte[sourceWidth * sourceHeight * channels];
        for (var index = 0; index < pixels.Length; index += channels)
        {
            pixels[index] = 40;
            pixels[index + 1] = 80;
            pixels[index + 2] = 200;
            if (transparentPng && (index / channels) % sourceWidth >= sourceWidth / 2)
                pixels[index + 3] = 128;
        }
        var source = BitmapSource.Create(
            sourceWidth,
            sourceHeight,
            96,
            96,
            transparentPng ? PixelFormats.Bgra32 : PixelFormats.Bgr24,
            null,
            pixels,
            sourceWidth * channels);
        BitmapEncoder encoder = transparentPng ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 95 };
        encoder.Frames.Add(BitmapFrame.Create(source));
        await using (var output = File.Create(sourcePath))
        {
            encoder.Save(output);
        }

        await context.Covers.AddCoversAsync(work.Id, [sourcePath]);

        var cover = Assert.Single(await context.Covers.GetCoversAsync(work.Id));
        Assert.EndsWith(".jpg", cover.FileName, StringComparison.Ordinal);
        var signature = await File.ReadAllBytesAsync(cover.FilePath);
        Assert.True(signature.Length > 3);
        Assert.Equal(0xFF, signature[0]);
        Assert.Equal(0xD8, signature[1]);
        using var input = File.OpenRead(cover.FilePath);
        var frame = BitmapFrame.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        Assert.Equal(expectedWidth, frame.PixelWidth);
        Assert.Equal(expectedHeight, frame.PixelHeight);
        var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgr24, null, 0);
        var pixel = new byte[3];
        converted.CopyPixels(new System.Windows.Int32Rect(expectedWidth / 4, expectedHeight / 2, 1, 1), pixel, 3, 0);
        if (transparentPng)
            Assert.All(pixel, channel => Assert.InRange(channel, (byte)245, byte.MaxValue));

        converted.CopyPixels(new System.Windows.Int32Rect(expectedWidth * 3 / 4, expectedHeight / 2, 1, 1), pixel, 3, 0);
        var expected = transparentPng ? new[] { 147, 167, 227 } : new[] { 40, 80, 200 };
        for (var channel = 0; channel < pixel.Length; channel++)
            Assert.InRange(Math.Abs(pixel[channel] - expected[channel]), 0, 5);
    }

    [Theory]
    [InlineData(760, 540)]
    [InlineData(640, 1000)]
    public async Task CoverImport_PreservesOriginalJpegBytesWithinSizeLimit(int width, int height)
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = new MediaWork { Title = "jpeg-cover-test", Kind = "book" };
        await context.Works.AddWorkAsync(work);
        var sourcePath = Path.Combine(context.Root, "source.jpeg");
        var encoder = new JpegBitmapEncoder { QualityLevel = 95 };
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96,
            PixelFormats.Bgr24, null, new byte[width * height * 3], width * 3)));
        await using (var output = File.Create(sourcePath))
        {
            encoder.Save(output);
        }

        await context.Covers.AddCoversAsync(work.Id, [sourcePath]);

        var cover = Assert.Single(await context.Covers.GetCoversAsync(work.Id));
        Assert.EndsWith(".jpg", cover.FileName, StringComparison.Ordinal);
        Assert.Equal(await File.ReadAllBytesAsync(sourcePath), await File.ReadAllBytesAsync(cover.FilePath));
    }

    [Fact]
    public async Task CoverImport_RejectsInvalidImageContentWithoutLeavingFiles()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = new MediaWork { Title = "invalid-cover-test", Kind = "book" };
        await context.Works.AddWorkAsync(work);
        var sourcePath = Path.Combine(context.Root, "invalid.png");
        await File.WriteAllTextAsync(sourcePath, "not an image");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context.Covers.AddCoversAsync(work.Id, [sourcePath]));

        Assert.Empty(await context.Covers.GetCoversAsync(work.Id));
        var coverDirectory = context.Database.GetCoverDirectory(work.Id);
        Assert.False(Directory.Exists(coverDirectory)
                     && Directory.EnumerateFiles(coverDirectory, "*", SearchOption.TopDirectoryOnly).Any());
    }

    [Fact]
    public async Task ExperienceChronology_RejectsCompletionBeforeStart()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = new MediaWork { Title = "chronology-test", Kind = "book" };
        await context.Works.AddWorkAsync(work);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context.Experiences.AddExperienceAsync(new MediaExperience
            {
                WorkId = work.Id,
                StartedOn = new DateOnly(2026, 8, 10),
                CompletedOn = new DateOnly(2026, 8, 9)
            }));

        Assert.Contains("Completion date", exception.Message, StringComparison.Ordinal);
        Assert.Empty(await context.Experiences.GetExperiencesAsync(work.Id));
    }

    private sealed class PausingCoverSources(string sourcePath) : IReadOnlyList<string>, IDisposable
    {
        private readonly ManualResetEventSlim _resume = new(false);
        public TaskCompletionSource FirstCoverStaged { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Count => 2;
        public string this[int index] => index is 0 or 1 ? sourcePath : throw new ArgumentOutOfRangeException(nameof(index));

        public IEnumerator<string> GetEnumerator()
        {
            yield return sourcePath;
            FirstCoverStaged.TrySetResult();
            if (!_resume.Wait(TimeSpan.FromSeconds(15)))
            {
                throw new TimeoutException("Timed out waiting to resume the cover import.");
            }
            yield return sourcePath;
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public void Resume() => _resume.Set();
        public void Dispose() => _resume.Dispose();
    }
}
