using Whisper.net.LibraryLoader;

namespace Gaggle.Speech;

/// <summary>
/// Which native whisper.cpp build does the work: the Vulkan one on a graphics card, or
/// the plain one on the processor.
///
/// Both ship. Whisper.net tries the runtimes it finds in order and keeps the first that
/// loads, and Vulkan comes before the CPU in that order, so a machine whose graphics
/// driver provides Vulkan — NVIDIA, AMD and Intel all do, nothing else to install —
/// gets the GPU, and anything else falls through to the CPU exactly as before. CUDA is
/// deliberately not shipped: it would ask every pilot for the CUDA Toolkit.
///
/// The choice is made once per process, by the first <c>WhisperFactory</c>, which is
/// why <see cref="Configure"/> must run before any model loads and why changing
/// <c>ForceCpu</c> takes a restart.
/// </summary>
public static class SpeechRuntime
{
    private static bool _configured;

    /// <summary>
    /// Restricts Whisper.net to the processor builds when asked. Call once at start-up,
    /// before the first model load; later calls do nothing.
    /// </summary>
    public static void Configure(bool forceCpu)
    {
        if (_configured)
        {
            return;
        }

        _configured = true;

        if (forceCpu)
        {
            RuntimeOptions.RuntimeLibraryOrder = [RuntimeLibrary.Cpu, RuntimeLibrary.CpuNoAvx];
        }
    }

    /// <summary>
    /// The runtime actually loaded — "Vulkan", "Cpu" — or null before the first model
    /// has loaded. Worth showing: the GPU build falling back to the CPU is silent, and
    /// "it got slow" is otherwise all anyone would have to go on.
    /// </summary>
    public static string? Loaded
    {
        get
        {
            string name = $"{RuntimeOptions.LoadedLibrary}";
            return name.Length == 0 ? null : name;
        }
    }
}
