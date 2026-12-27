using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Tests;

public sealed class CostumePictureTests
{
    // A kept costume picture comes back as it was; one that is missing, cut short, of another size or not one is drawn again.
    [Fact]
    public void AKeptPictureIsReadBackOrNotAtAll()
    {
        var folder = Directory.CreateTempSubdirectory("waddamburo-pictures");
        try
        {
            var file = Path.Combine(folder.FullName, "costumes", "3-001");
            var pixels = new byte[32 * 32 * 4];
            new Random(1).NextBytes(pixels);
            Assert.Null(SdlDonRenderer.ReadPicture(file, 32));
            SdlDonRenderer.WritePicture(file, pixels);
            Assert.Equal(pixels, SdlDonRenderer.ReadPicture(file, 32));
            Assert.Null(SdlDonRenderer.ReadPicture(file, 16));
            Assert.Null(SdlDonRenderer.ReadPicture(file, 64));
            Assert.Equal([file], Directory.GetFiles(Path.GetDirectoryName(file)!));
            File.WriteAllBytes(file, File.ReadAllBytes(file)[..2000]);
            Assert.Null(SdlDonRenderer.ReadPicture(file, 32));
            File.WriteAllText(file, "not a picture");
            Assert.Null(SdlDonRenderer.ReadPicture(file, 32));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
