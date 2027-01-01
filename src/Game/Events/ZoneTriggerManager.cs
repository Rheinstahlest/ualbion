using System;
using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.MapEvents;

namespace UAlbion.Game.Events;

/// <summary>
/// Zentraler State-Manager für Map-Events (2D & 3D).
/// Blockiert Race-Conditions durch Active Chain Locking.
/// </summary>
public class ZoneTriggerManager : UAlbion.Api.Eventing.Component
{
    // Speichert laufende Event-Ketten, um paralleles Feuern desselben Skripts zu blockieren
    readonly HashSet<int> _activeEventChains = new();

    // Widescreen-Debouncing für Bewegungen über Kachel-Grenzen hinweg
    int _lastZoneEventIndex = -1;
    DateTime _lastTriggerTime = DateTime.MinValue;

    public ZoneTriggerManager()
    {
        OnAsync<ZoneEnteredEvent>(OnZoneEnteredAsync);
    }

    async AlbionTask OnZoneEnteredAsync(ZoneEnteredEvent e)
    {
        if (e.Zone?.Node == null || e.Zone.EventIndex == EventNode.UnusedEventId)
            return;

        var time = DateTime.Now;

        // 1. Spatial Debouncing: Verhindert 3x3-Stottern im selben Frame
        if (e.Zone.EventIndex == _lastZoneEventIndex && (time - _lastTriggerTime).TotalMilliseconds < 300)
            return;

        // 2. Active Chain Locking: Blockiert zweite Ausführung, während das Skript noch läuft
        if (_activeEventChains.Contains(e.Zone.EventIndex))
            return;

        // Lock setzen und ausführen
        _activeEventChains.Add(e.Zone.EventIndex);
        _lastZoneEventIndex = e.Zone.EventIndex;
        _lastTriggerTime = time;

        try
        {
            var source = new EventSource(e.MapId, e.TriggerType, e.Zone.X, e.Zone.Y);

            // await erzwingt die synchrone Abwicklung. Die Engine evaluiert 
            // Switches wie "Falle ausgelöst" jetzt fehlerfrei selbst.
            await RaiseA(new TriggerChainEvent(e.EventSet, e.Zone.EventIndex, source));
        }
        finally
        {
            // Lock aufheben.
            _activeEventChains.Remove(e.Zone.EventIndex);
        }
    }
}