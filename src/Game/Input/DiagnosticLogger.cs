using System;
using System.IO;
using UAlbion.Api.Eventing;
using UAlbion.Game.Events;
using UAlbion.Core.Events;
using UAlbion.Game.Gui; // Für UI Events

namespace UAlbion.Game.Input;

public class DiagnosticLogger : Component, IDisposable
{
    private StreamWriter _writer;

    protected override void Subscribed()
    {
        try
        {
            var fs = new FileStream("ualbion_freeze_diag.log", FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
            // AutoFlush = true zwingt C#, jeden String SOFORT physisch auf die Festplatte zu brennen.
            _writer = new StreamWriter(fs) { AutoFlush = true }; 
            _writer.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] --- IMMEDIATE PROFILER INITIATED ---");

            // Wir loggen die kritischen Zustandswechsel. Das Event, das als LETZTES im Log 
            // steht, bevor das Spiel hängt, ist unser Täter.
            On<HoverEvent>(Log);
            On<BlurEvent>(Log);
            On<PushInputModeEvent>(Log);
            On<PopInputModeEvent>(Log);
            On<InputModeEvent>(Log);
            On<PushMouseModeEvent>(Log);
            On<PopMouseModeEvent>(Log);
            On<MouseModeEvent>(Log);
            On<UiLeftClickEvent>(Log);
            On<UiRightClickEvent>(Log);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Logger Error] {ex.Message}");
        }
        
        base.Subscribed();
    }

    private void Log(IEvent e)
    {
        if (_writer == null) return;
        try 
        { 
            // Schreibt in der exakten Millisekunde des Auftretens direkt auf den Speicher
            _writer.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {e.GetType().Name} | {e}"); 
        }
        catch { }
    }

    protected override void Unsubscribed()
    {
        _writer?.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] --- PROFILER STOPPED ---");
        Dispose();
        base.Unsubscribed();
    }

    public void Dispose()
    {
        _writer?.Dispose();
        _writer = null;
        GC.SuppressFinalize(this);
    }
}