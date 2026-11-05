// Cloth — an XPBD cloth studio on raw Win32, WGL and OpenGL 4.3 core, with no dependencies beyond
// the .NET base class library. See README.md for the controls and the model.
using Cloth.Native;

namespace Cloth;

internal static class Program
{
    static int Main()
    {
        try
        {
            using var studio = new Studio.Studio();
            studio.Run();
            return 0;
        }
        catch (Exception error)
        {
            string details = error.ToString();
            string log = Path.Combine(AppContext.BaseDirectory, "cloth-error.log");
            try
            {
                File.WriteAllText(log, details);
            }
            catch (Exception logError) when (logError is IOException or UnauthorizedAccessException)
            {
                log = "(the log could not be written)";
            }
            Win32.MessageBoxW(0, $"{error.Message}\n\nDetails: {log}", "Cloth Studio", Win32.MbIconError);
            return 1;
        }
    }
}
