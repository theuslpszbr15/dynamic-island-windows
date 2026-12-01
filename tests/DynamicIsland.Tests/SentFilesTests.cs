using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class SentFilesTests
{
    [Fact]
    public void TheAnswerAndItsFilesAreSplit()
    {
        var (text, files) = SentFiles.Split("Print tirado.\n" + JarvisBrain.Attachment + @"C:\Users\x\Pictures\Jarvis 1.png" + "\n" +
                                            JarvisBrain.Attachment + @" C:\Users\x\Documents\nota.txt ");
        Assert.Equal("Print tirado.", text);
        Assert.Equal([@"C:\Users\x\Pictures\Jarvis 1.png", @"C:\Users\x\Documents\nota.txt"], files);
        Assert.Empty(SentFiles.Split("Só texto, sem arquivo.").Files);
    }

    [Theory]
    [InlineData(@"C:\x\print.PNG", true, false)]
    [InlineData(@"C:\x\foto.jpeg", true, false)]
    [InlineData(@"C:\x\relatorio.pdf", false, false)]
    [InlineData(@"C:\x\setup.exe", false, true)]
    [InlineData(@"C:\x\script.PS1", false, true)]
    [InlineData(@"C:\x\atalho.lnk", false, true)]
    [InlineData(@"C:\x\pagina.url", false, true)]
    public void PicturesPreviewAndProgramsNeverRun(string path, bool picture, bool runnable)
    {
        Assert.Equal(picture, SentFiles.IsPicture(path));
        // the answer's text comes from the model: a program in it only opens its folder
        Assert.Equal(runnable, SentFiles.IsRunnable(path));
    }
}
