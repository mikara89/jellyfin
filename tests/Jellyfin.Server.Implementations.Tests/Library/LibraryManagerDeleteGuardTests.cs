using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AutoFixture;
using AutoFixture.AutoMoq;
using Emby.Naming.Common;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.IO;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.MediaInfo;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;
using ServerLibraryManager = Emby.Server.Implementations.Library.LibraryManager;

namespace Jellyfin.Server.Implementations.Tests.Library;

public sealed class LibraryManagerDeleteGuardTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _metadataPath;
    private readonly string _peoplePath;
    private readonly CapturingLogger _logger = new();
    private readonly Mock<IItemPersistenceService> _persistence = new();
    private readonly IServerConfigurationManager _previousConfiguration = BaseItem.ConfigurationManager;
    private readonly IFileSystem _previousFileSystem = BaseItem.FileSystem;
    private readonly IMediaSourceManager _previousMediaSourceManager = BaseItem.MediaSourceManager;

    public LibraryManagerDeleteGuardTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        _metadataPath = Path.Combine(_tempDir, "metadata");
        _peoplePath = Path.Combine(_metadataPath, "People");
        Directory.CreateDirectory(Path.Combine(_peoplePath, "M", "Mairghread Scott"));
        File.WriteAllText(Path.Combine(_peoplePath, "M", "Mairghread Scott", "folder.jpg"), "image");
    }

    public void Dispose()
    {
        BaseItem.ConfigurationManager = _previousConfiguration;
        BaseItem.FileSystem = _previousFileSystem;
        BaseItem.MediaSourceManager = _previousMediaSourceManager;

        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, true);
        }
    }

    [Fact]
    public void DeleteItemsUnsafeFast_PersonAtPeopleRoot_KeepsTheSharedFolderAndDeletesTheRow()
    {
        var manager = CreateManager();
        var person = new Person { Id = Guid.NewGuid(), Name = "??????", Path = _peoplePath };

        manager.DeleteItemsUnsafeFast([person], deleteSourceFiles: true);

        Assert.True(Directory.Exists(_peoplePath));
        Assert.True(File.Exists(Path.Combine(_peoplePath, "M", "Mairghread Scott", "folder.jpg")));
        _persistence.Verify(
            p => p.DeleteItem(It.Is<IReadOnlyList<Guid>>(ids => ids.Contains(person.Id))),
            Times.Once);
        Assert.Contains(
            _logger.Entries,
            e => e.Level == LogLevel.Warning
                && e.Message.Contains(_peoplePath, StringComparison.Ordinal)
                && e.Message.Contains("??????", StringComparison.Ordinal));
    }

    [Fact]
    public void DeleteItem_PersonAtPeopleRoot_KeepsTheSharedFolderAndDeletesTheRow()
    {
        var manager = CreateManager();
        var person = new Person { Id = Guid.NewGuid(), Name = "??????", Path = _peoplePath };

        manager.DeleteItem(person, new DeleteOptions { DeleteFileLocation = true });

        Assert.True(Directory.Exists(_peoplePath));
        Assert.True(File.Exists(Path.Combine(_peoplePath, "M", "Mairghread Scott", "folder.jpg")));
        _persistence.Verify(
            p => p.DeleteItem(It.Is<IReadOnlyList<Guid>>(ids => ids.Contains(person.Id))),
            Times.Once);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteItemsUnsafeFast_ItemAtOrAboveInternalMetadataPath_KeepsTheTree(bool atMetadataPath)
    {
        var manager = CreateManager();
        var path = atMetadataPath ? _metadataPath : _tempDir;
        var item = new Person { Id = Guid.NewGuid(), Name = "metadata", Path = path };

        manager.DeleteItemsUnsafeFast([item], deleteSourceFiles: true);

        Assert.True(Directory.Exists(_metadataPath));
        Assert.True(Directory.Exists(_peoplePath));
        Assert.True(File.Exists(Path.Combine(_peoplePath, "M", "Mairghread Scott", "folder.jpg")));
        _persistence.Verify(
            p => p.DeleteItem(It.Is<IReadOnlyList<Guid>>(ids => ids.Contains(item.Id))),
            Times.Once);
    }

    [Fact]
    public void DeleteItemsUnsafeFast_OrdinaryFolder_StillDeletesItsOwnDirectory()
    {
        var manager = CreateManager();
        var folderPath = Path.Combine(_tempDir, "media", "Movie");
        Directory.CreateDirectory(folderPath);
        File.WriteAllText(Path.Combine(folderPath, "movie.mkv"), "movie");
        var item = new Folder { Id = Guid.NewGuid(), Name = "Movie", Path = folderPath };

        manager.DeleteItemsUnsafeFast([item], deleteSourceFiles: true);

        Assert.False(Directory.Exists(folderPath));
        _persistence.Verify(
            p => p.DeleteItem(It.Is<IReadOnlyList<Guid>>(ids => ids.Contains(item.Id))),
            Times.Once);
    }

    [Fact]
    public void GetOrCreatePerson_DifferentUnsanitizableNames_GetDifferentPathsAndIds()
    {
        var manager = CreateManager();

        var first = manager.GetOrCreatePerson("??????");
        var second = manager.GetOrCreatePerson("<>");

        Assert.NotEqual(first.Path, second.Path);
        Assert.NotEqual(first.Id, second.Id);
        Assert.StartsWith(_peoplePath + Path.DirectorySeparatorChar, first.Path, StringComparison.Ordinal);
        Assert.StartsWith(_peoplePath + Path.DirectorySeparatorChar, second.Path, StringComparison.Ordinal);
        Assert.True(Directory.Exists(first.Path));
        Assert.True(Directory.Exists(second.Path));
    }

    private ServerLibraryManager CreateManager()
    {
        var fixture = new Fixture().Customize(new AutoMoqCustomization());
        fixture.Register(() => new NamingOptions());

        var paths = new Mock<IServerApplicationPaths>();
        paths.SetupGet(p => p.InternalMetadataPath).Returns(_metadataPath);
        paths.SetupGet(p => p.ProgramDataPath).Returns(_tempDir);
        paths.SetupGet(p => p.PeoplePath).Returns(_peoplePath);
        paths.SetupGet(p => p.ArtistsPath).Returns(Path.Combine(_metadataPath, "artists"));
        paths.SetupGet(p => p.GenrePath).Returns(Path.Combine(_metadataPath, "Genre"));
        paths.SetupGet(p => p.StudioPath).Returns(Path.Combine(_metadataPath, "Studio"));
        paths.SetupGet(p => p.YearPath).Returns(Path.Combine(_metadataPath, "Year"));
        paths.SetupGet(p => p.MusicGenrePath).Returns(Path.Combine(_metadataPath, "MusicGenre"));

        var configuration = fixture.Freeze<Mock<IServerConfigurationManager>>();
        configuration.SetupGet(c => c.Configuration).Returns(new ServerConfiguration());
        configuration.SetupGet(c => c.ApplicationPaths).Returns(paths.Object);
        BaseItem.ConfigurationManager = configuration.Object;

        var fileSystem = new Mock<IFileSystem>();
        fileSystem
            .Setup(f => f.GetValidFilename(It.IsAny<string>()))
            .Returns((string name) => new string(name
                .Where(c => c >= ' '
                    && c != '<'
                    && c != '>'
                    && c != '|'
                    && c != ':'
                    && c != '*'
                    && c != '?'
                    && c != '\\'
                    && c != '/'
                    && !char.IsControl(c))
                .ToArray()));
        fileSystem
            .Setup(f => f.GetFileSystemInfo(It.IsAny<string>()))
            .Returns((string path) => new FileSystemMetadata
            {
                FullName = path,
                IsDirectory = true,
                Exists = true
            });
        BaseItem.FileSystem = fileSystem.Object;
        BaseItem.MediaSourceManager = Mock.Of<IMediaSourceManager>(
            m => m.GetPathProtocol(It.IsAny<string>()) == MediaProtocol.File);

        var loggerFactory = new Mock<ILoggerFactory>();
        loggerFactory.Setup(f => f.CreateLogger(It.IsAny<string>())).Returns(_logger);
        fixture.Inject<ILoggerFactory>(loggerFactory.Object);
        fixture.Inject<IItemPersistenceService>(_persistence.Object);

        var externalDataManager = new Mock<IExternalDataManager>();
        fixture.Inject(new Lazy<IExternalDataManager>(() => externalDataManager.Object));

        return fixture.Create<ServerLibraryManager>();
    }

    private sealed class CapturingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }
}
