using System;
using System.IO;
using System.Linq;
using MediaBrowser.Common.Extensions;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.IO;
using Moq;
using Xunit;

namespace Jellyfin.Controller.Tests.Entities;

[Collection("LibraryManagerTests")]
public sealed class PersonTests : IDisposable
{
    private const string PeopleRoot = "/metadata/People";

    private readonly IServerConfigurationManager _previousConfiguration = BaseItem.ConfigurationManager;
    private readonly IFileSystem _previousFileSystem = BaseItem.FileSystem;

    public void Dispose()
    {
        BaseItem.ConfigurationManager = _previousConfiguration;
        BaseItem.FileSystem = _previousFileSystem;
    }

    [Fact]
    public void GetPath_UnsanitizableName_IsStrictlyBelowThePeopleRoot()
    {
        SetUpPaths();

        var path = Person.GetPath("??????");

        Assert.NotEqual(PeopleRoot, path);
        Assert.StartsWith(PeopleRoot + Path.DirectorySeparatorChar, path, StringComparison.Ordinal);
        Assert.Contains("_-" + "??????".GetMD5().ToString("N"), path, StringComparison.Ordinal);
    }

    [Fact]
    public void GetPath_OrdinaryName_KeepsTheLetterSubFolder()
    {
        SetUpPaths();

        Assert.Equal(
            Path.Combine(PeopleRoot, "M", "Mairghread Scott"),
            Person.GetPath("Mairghread Scott"));
    }

    [Theory]
    [InlineData("??????", "<>")]
    [InlineData(" . ", "\u0001\u0002")]
    public void GetPath_DifferentUnsanitizableNames_StayApart(string first, string second)
    {
        SetUpPaths();

        Assert.NotEqual(Person.GetPath(first), Person.GetPath(second));
    }

    private static void SetUpPaths()
    {
        var paths = new Mock<IServerApplicationPaths>();
        paths.SetupGet(p => p.PeoplePath).Returns(PeopleRoot);

        var configuration = new Mock<IServerConfigurationManager>();
        configuration.SetupGet(c => c.ApplicationPaths).Returns(paths.Object);
        BaseItem.ConfigurationManager = configuration.Object;

        var fileSystem = new Mock<IFileSystem>();
        fileSystem
            .Setup(x => x.GetValidFilename(It.IsAny<string>()))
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
        BaseItem.FileSystem = fileSystem.Object;
    }
}
