import { useState } from 'react';
import {
  Flag,
  FlaskConical,
  Goal,
  ShieldAlert,
  X,
} from 'lucide-react';
import type { SportEvent } from '../types/betting';

interface DemoSimulatorModalProps {
  isOpen: boolean;
  onClose: () => void;
  events: SportEvent[];
  isBackendConnected: boolean;
  onSimulateGoalLocal: (eventId: string, side: 'home' | 'away') => void;
  onSimulateToggleSuspensionLocal: (eventId: string) => void;
  onSimulateFinishLocal: (eventId: string, action: 'finish' | 'cancel') => void;
}

export function DemoSimulatorModal({
  isOpen,
  onClose,
  events,
  isBackendConnected,
  onSimulateGoalLocal,
  onSimulateToggleSuspensionLocal,
  onSimulateFinishLocal,
}: DemoSimulatorModalProps) {
  const [selectedEventId, setSelectedEventId] = useState<string>('');
  const [goalSide, setGoalSide] = useState<'home' | 'away'>('home');
  const [finishMode, setFinishMode] = useState<'finish' | 'cancel'>('finish');
  const [isBusy, setIsBusy] = useState<boolean>(false);
  const [logText, setLogText] = useState<string | null>(null);

  if (!isOpen) {
    return null;
  }

  const effectiveEventId =
    events.some((e) => e.id === selectedEventId)
      ? selectedEventId
      : (events[0]?.id ?? '');

  const selectedEvent = events.find((e) => e.id === effectiveEventId);

  const runDemoAction = async (
    endpointPath: string,
    body: Record<string, unknown>,
    localFallback: () => void,
    successLabel: string
  ) => {
    if (!effectiveEventId) return;

    if (!isBackendConnected) {
      localFallback();
      setLogText(`${successLabel} (symulacja lokalna — tryb offline).`);
      return;
    }

    setIsBusy(true);
    try {
      const response = await fetch(endpointPath, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(body),
      });

      const payload = await response.json().catch(() => null);

      if (response.ok) {
        setLogText(`${successLabel} — wysłano przez backend (${endpointPath}).`);
      } else if (response.status === 404) {
        localFallback();
        setLogText(
          `${successLabel} — zasymulowano w UI (endpoint ${endpointPath} nie jest jeszcze wdrożony na backendzie).`
        );
      } else {
        setLogText(
          payload?.error ??
            `Backend odrzucił symulację (HTTP ${response.status}) dla ${endpointPath}.`
        );
      }
    } catch {
      setLogText(`Błąd połączenia z serwerem dla ${endpointPath}.`);
    } finally {
      setIsBusy(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 bg-black/75 backdrop-blur-sm flex items-center justify-center p-4">
      <div className="bg-card border border-dusk-plum rounded-2xl max-w-lg w-full shadow-2xl shadow-black overflow-hidden">
        <div className="flex items-center justify-between px-5 py-4 border-b border-dusk-plum bg-surface/60">
          <div className="flex items-center gap-2">
            <FlaskConical className="w-5 h-5 text-purple-300" />
            <div>
              <h2 className="text-sm font-bold text-white">
                Panel Symulatora (Demo na obronę)
              </h2>
              <p className="text-[11px] text-mist">
                Wyzwalanie zdarzeń Live, zawieszenia VAR oraz rozliczeń kuponów
              </p>
            </div>
          </div>

          <button
            onClick={onClose}
            aria-label="Zamknij panel symulatora"
            className="text-mist hover:text-white p-1.5 rounded-lg hover:bg-indigo-slate transition cursor-pointer"
          >
            <X className="w-5 h-5" />
          </button>
        </div>

        <div className="p-5 space-y-4">
          {events.length === 0 ? (
            <div className="text-xs text-mist text-center py-4">
              Brak meczów na liście do symulacji.
            </div>
          ) : (
            <>
              <div>
                <label className="block text-xs text-mist mb-1.5">
                  Wybierz mecz do symulacji:
                </label>
                <select
                  value={effectiveEventId}
                  onChange={(e) => setSelectedEventId(e.target.value)}
                  className="w-full bg-surface border border-dusk-plum rounded-lg px-3 py-2 text-xs font-semibold text-white focus:outline-none focus:border-royal-border"
                >
                  {events.map((ev) => (
                    <option key={ev.id} value={ev.id}>
                      {ev.league}: {ev.homeTeam} – {ev.awayTeam} ({ev.startTime})
                    </option>
                  ))}
                </select>
              </div>

              {/* Akcja 1: +1 Gol */}
              <div className="bg-surface border border-dusk-plum rounded-xl p-3.5 space-y-2.5">
                <div className="flex items-center justify-between">
                  <span className="text-xs font-semibold text-white flex items-center gap-1.5">
                    <Goal className="w-4 h-4 text-emerald-400" />
                    1. Zdarzenie bramkowe (+1 Gol + zmiana kursów)
                  </span>
                  <div className="flex gap-1 text-[11px]">
                    <button
                      type="button"
                      onClick={() => setGoalSide('home')}
                      className={`px-2 py-0.5 rounded border cursor-pointer ${
                        goalSide === 'home'
                          ? 'bg-royal text-white border-royal-border'
                          : 'bg-abyss text-mist border-dusk-plum'
                      }`}
                    >
                      Gospodarze
                    </button>
                    <button
                      type="button"
                      onClick={() => setGoalSide('away')}
                      className={`px-2 py-0.5 rounded border cursor-pointer ${
                        goalSide === 'away'
                          ? 'bg-royal text-white border-royal-border'
                          : 'bg-abyss text-mist border-dusk-plum'
                      }`}
                    >
                      Goście
                    </button>
                  </div>
                </div>

                <button
                  disabled={isBusy}
                  onClick={() =>
                    runDemoAction(
                      `/api/demo/events/${effectiveEventId}/goal`,
                      { side: goalSide },
                      () => onSimulateGoalLocal(effectiveEventId, goalSide),
                      `Dodano +1 gol (${goalSide === 'home' ? selectedEvent?.homeTeam : selectedEvent?.awayTeam})`
                    )
                  }
                  className="w-full py-2 px-3 rounded-lg text-xs font-bold bg-emerald-600/90 hover:bg-emerald-500 text-white border border-emerald-400/60 transition cursor-pointer disabled:opacity-50"
                >
                  +1 Gol ({goalSide === 'home' ? '1' : '2'})
                </button>
              </div>

              {/* Akcja 2: VAR / Zawieś rynek */}
              <div className="bg-surface border border-dusk-plum rounded-xl p-3.5 space-y-2.5">
                <div className="text-xs font-semibold text-white flex items-center gap-1.5">
                  <ShieldAlert className="w-4 h-4 text-amber-400" />
                  2. Blokada bezpieczeństwa (Suspended Market / VAR)
                </div>

                <button
                  disabled={isBusy}
                  onClick={() =>
                    runDemoAction(
                      `/api/demo/events/${effectiveEventId}/toggle-suspension`,
                      {},
                      () => onSimulateToggleSuspensionLocal(effectiveEventId),
                      'Przełączono zawieszenie rynku (VAR)'
                    )
                  }
                  className="w-full py-2 px-3 rounded-lg text-xs font-bold bg-amber-600/90 hover:bg-amber-500 text-white border border-amber-400/60 transition cursor-pointer disabled:opacity-50"
                >
                  {selectedEvent?.markets[0]?.isSuspended
                    ? 'Wznów rynek (Zdejmij blokadę VAR)'
                    : 'VAR / Zawieś rynek'}
                </button>
              </div>

              {/* Akcja 3: Zakończ / Odwołaj mecz */}
              <div className="bg-surface border border-dusk-plum rounded-xl p-3.5 space-y-2.5">
                <div className="flex items-center justify-between">
                  <span className="text-xs font-semibold text-white flex items-center gap-1.5">
                    <Flag className="w-4 h-4 text-rose-400" />
                    3. Rozliczenie meczu i kuponów
                  </span>
                  <div className="flex gap-1 text-[11px]">
                    <button
                      type="button"
                      onClick={() => setFinishMode('finish')}
                      className={`px-2 py-0.5 rounded border cursor-pointer ${
                        finishMode === 'finish'
                          ? 'bg-royal text-white border-royal-border'
                          : 'bg-abyss text-mist border-dusk-plum'
                      }`}
                    >
                      Zakończ (Final)
                    </button>
                    <button
                      type="button"
                      onClick={() => setFinishMode('cancel')}
                      className={`px-2 py-0.5 rounded border cursor-pointer ${
                        finishMode === 'cancel'
                          ? 'bg-royal text-white border-royal-border'
                          : 'bg-abyss text-mist border-dusk-plum'
                      }`}
                    >
                      Odwołaj (Void)
                    </button>
                  </div>
                </div>

                <button
                  disabled={isBusy}
                  onClick={() =>
                    runDemoAction(
                      `/api/demo/events/${effectiveEventId}/${finishMode}`,
                      {},
                      () => onSimulateFinishLocal(effectiveEventId, finishMode),
                      finishMode === 'finish'
                        ? 'Zakończono mecz (Final) i rozliczono zakłady'
                        : 'Odwołano mecz (Canceled / Void)'
                    )
                  }
                  className="w-full py-2 px-3 rounded-lg text-xs font-bold bg-royal hover:bg-royal-hover text-white border border-royal-border transition cursor-pointer disabled:opacity-50"
                >
                  {finishMode === 'finish'
                    ? 'Zakończ mecz (Rozlicz kupony)'
                    : 'Odwołaj mecz (Zwrot Void 1.00)'}
                </button>
              </div>
            </>
          )}

          {logText && (
            <div className="p-2.5 rounded-lg text-[11px] bg-abyss border border-royal-border/50 text-purple-200">
              {logText}
            </div>
          )}
        </div>
      </div>
    </div>
  );
}