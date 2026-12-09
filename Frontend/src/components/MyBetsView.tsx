import { useCallback, useEffect, useState } from 'react';
import {
  AlertCircle,
  Banknote,
  CheckCircle2,
  Clock,
  RefreshCw,
} from 'lucide-react';
import {
  normalizeSelectionStatus,
  normalizeSlipStatus,
  normalizeSlipType,
  type CashoutQuote,
  type NormalizedSelectionStatus,
  type NormalizedSlipStatus,
  type UserBetSlipDto,
  type WalletState,
} from '../types/betting';

interface MyBetsViewProps {
  isBackendConnected: boolean;
  refreshTrigger: number;
  mockSlips: UserBetSlipDto[];
  onMockCashout: (slipId: string, amount: number) => void;
  onWalletUpdated: (wallet: Partial<WalletState>) => void;
  onRefreshWallet: () => Promise<void>;
}

export function MyBetsView({
  isBackendConnected,
  refreshTrigger,
  mockSlips,
  onMockCashout,
  onWalletUpdated,
  onRefreshWallet,
}: MyBetsViewProps) {
  const [slips, setSlips] = useState<UserBetSlipDto[]>([]);
  const [activeTab, setActiveTab] = useState<'OPEN' | 'SETTLED'>('OPEN');
  const [hasLoadedOnce, setHasLoadedOnce] = useState<boolean>(false);
  const [isRefreshing, setIsRefreshing] = useState<boolean>(false);
  const [quotes, setQuotes] = useState<Record<string, CashoutQuote>>({});
  const [busySlipId, setBusySlipId] = useState<string | null>(null);
  const [banner, setBanner] = useState<{
    type: 'success' | 'error';
    text: string;
  } | null>(null);

  useEffect(() => {
    if (!isBackendConnected) {
      return;
    }

    let cancelled = false;

    fetch('/api/slips')
      .then(async (response) => {
        if (!response.ok) {
          throw new Error(`HTTP ${response.status}`);
        }
        const data: UserBetSlipDto[] = await response.json();
        if (!cancelled) {
          setSlips(Array.isArray(data) ? data : []);
          setHasLoadedOnce(true);
        }
      })
      .catch(() => {
        if (!cancelled) {
          setBanner({
            type: 'error',
            text: 'Nie udało się pobrać listy kuponów z GET /api/slips.',
          });
          setHasLoadedOnce(true);
        }
      });

    return () => {
      cancelled = true;
    };
  }, [isBackendConnected, refreshTrigger]);

  const handleManualRefresh = useCallback(async () => {
    if (!isBackendConnected) {
      setBanner({
        type: 'success',
        text: 'Lista lokalnych kuponów (tryb mock) jest aktualna.',
      });
      return;
    }

    setIsRefreshing(true);
    setBanner(null);
    try {
      const response = await fetch('/api/slips');
      if (!response.ok) {
        throw new Error(`HTTP ${response.status}`);
      }
      const data: UserBetSlipDto[] = await response.json();
      setSlips(Array.isArray(data) ? data : []);
      setHasLoadedOnce(true);
    } catch {
      setBanner({
        type: 'error',
        text: 'Nie udało się pobrać listy kuponów z GET /api/slips.',
      });
    } finally {
      setIsRefreshing(false);
    }
  }, [isBackendConnected]);

  const handleCheckCashout = async (slipId: string) => {
    setBanner(null);

    if (!isBackendConnected) {
      const target = mockSlips.find((s) => s.id === slipId);
      if (!target) return;

      const offer = Number((target.grossStake * 0.92).toFixed(2));
      setQuotes((prev) => ({
        ...prev,
        [slipId]: {
          slipId,
          amount: offer,
          isAvailable: true,
          message: null,
        },
      }));
      return;
    }

    setBusySlipId(slipId);

    try {
      const response = await fetch(`/api/slips/${slipId}/cashout`);
      const payload = await response.json().catch(() => null);

      if (!response.ok) {
        setBanner({
          type: 'error',
          text:
            payload?.error ??
            `Cash-out niedostępny dla tego kuponu (HTTP ${response.status}).`,
        });
        return;
      }

      const rawAmount =
        payload?.cashoutAmount ??
        payload?.amount ??
        payload?.offerAmount ??
        payload?.value ??
        0;
      const available =
        typeof payload?.isAvailable === 'boolean'
          ? payload.isAvailable
          : typeof payload?.available === 'boolean'
            ? payload.available
            : rawAmount > 0;

      setQuotes((prev) => ({
        ...prev,
        [slipId]: {
          slipId,
          amount: Number(rawAmount),
          isAvailable: available,
          message: payload?.reason ?? payload?.message ?? null,
        },
      }));
    } catch {
      setBanner({
        type: 'error',
        text: 'Błąd połączenia podczas wyceny Cash-out.',
      });
    } finally {
      setBusySlipId(null);
    }
  };

  const handleExecuteCashout = async (slipId: string) => {
    setBanner(null);

    if (!isBackendConnected) {
      const quote = quotes[slipId];
      if (!quote) return;

      onMockCashout(slipId, quote.amount);
      setQuotes((prev) => {
        const next = { ...prev };
        delete next[slipId];
        return next;
      });
      setBanner({
        type: 'success',
        text: `Cash-out zrealizowany (tryb mock)! Wypłacono ${quote.amount.toFixed(2)} PLN na saldo dostępne.`,
      });
      return;
    }

    setBusySlipId(slipId);

    try {
      const currentQuote = quotes[slipId];
      const response = await fetch(`/api/slips/${slipId}/cashout`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          expectedAmount: currentQuote?.amount ?? null,
        }),
      });

      const payload = await response.json().catch(() => null);

      if (!response.ok) {
        setBanner({
          type: 'error',
          text:
            payload?.error ??
            `Nie udało się zrealizować Cash-out (HTTP ${response.status}).`,
        });
        return;
      }

      if (payload && typeof payload.availableBalance === 'number') {
        onWalletUpdated({
          availableBalance: payload.availableBalance,
          frozenBalance:
            typeof payload.frozenBalance === 'number'
              ? payload.frozenBalance
              : undefined,
          bonusBalance:
            typeof payload.bonusBalance === 'number'
              ? payload.bonusBalance
              : undefined,
        });
      } else {
        await onRefreshWallet();
      }

      setQuotes((prev) => {
        const next = { ...prev };
        delete next[slipId];
        return next;
      });

      const paidOut =
        payload?.settledPayout ?? payload?.cashoutAmount ?? payload?.amount;
      setBanner({
        type: 'success',
        text:
          typeof paidOut === 'number'
            ? `Cash-out zrealizowany! Wypłacono ${paidOut.toFixed(2)} PLN na saldo dostępne.`
            : 'Cash-out zrealizowany pomyślnie.',
      });

      await handleManualRefresh();
    } catch {
      setBanner({
        type: 'error',
        text: 'Błąd sieci podczas realizacji Cash-out.',
      });
    } finally {
      setBusySlipId(null);
    }
  };

  const effectiveSlips = isBackendConnected ? slips : mockSlips;
  const isLoading = isRefreshing || (isBackendConnected && !hasLoadedOnce);
  const openSlips = effectiveSlips.filter((s) => normalizeSlipStatus(s.status) === 'Open');
  const settledSlips = effectiveSlips.filter((s) => normalizeSlipStatus(s.status) !== 'Open');
  const displayedSlips = activeTab === 'OPEN' ? openSlips : settledSlips;

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3 bg-card border border-dusk-plum rounded-xl p-3 shadow-lg shadow-black/50">
        <div className="flex items-center gap-2">
          <button
            onClick={() => setActiveTab('OPEN')}
            className={`px-3.5 py-1.5 rounded-lg text-xs font-semibold transition cursor-pointer flex items-center gap-2 ${
              activeTab === 'OPEN'
                ? 'bg-royal text-white border border-royal-border'
                : 'bg-surface text-mist hover:text-white border border-dusk-plum'
            }`}
          >
            <Clock className="w-3.5 h-3.5" />
            Otwarte ({openSlips.length})
          </button>

          <button
            onClick={() => setActiveTab('SETTLED')}
            className={`px-3.5 py-1.5 rounded-lg text-xs font-semibold transition cursor-pointer flex items-center gap-2 ${
              activeTab === 'SETTLED'
                ? 'bg-royal text-white border border-royal-border'
                : 'bg-surface text-mist hover:text-white border border-dusk-plum'
            }`}
          >
            <CheckCircle2 className="w-3.5 h-3.5" />
            Rozliczone ({settledSlips.length})
          </button>
        </div>

        <button
          onClick={handleManualRefresh}
          disabled={isLoading}
          className="inline-flex items-center gap-1.5 text-xs text-mist hover:text-white bg-surface border border-dusk-plum px-3 py-1.5 rounded-lg transition cursor-pointer"
        >
          <RefreshCw className={`w-3.5 h-3.5 ${isLoading ? 'animate-spin' : ''}`} />
          {isBackendConnected ? 'Odśwież (GET /api/slips)' : 'Odśwież (Tryb Mock)'}
        </button>
      </div>

      {banner && (
        <div
          className={`p-3 rounded-xl text-xs flex items-start gap-2 border ${
            banner.type === 'success'
              ? 'bg-royal/70 text-white border-royal-border'
              : 'bg-rose-950/80 text-rose-200 border-rose-500/50'
          }`}
        >
          {banner.type === 'success' ? (
            <CheckCircle2 className="w-4 h-4 shrink-0 mt-0.5 text-purple-200" />
          ) : (
            <AlertCircle className="w-4 h-4 shrink-0 mt-0.5 text-rose-300" />
          )}
          <span>{banner.text}</span>
        </div>
      )}

      {isLoading && effectiveSlips.length === 0 ? (
        <div className="bg-card border border-dusk-plum rounded-xl p-8 text-center text-sm text-mist">
          Pobieranie kuponów użytkownika...
        </div>
      ) : displayedSlips.length === 0 ? (
        <div className="bg-card border border-dusk-plum rounded-xl p-8 text-center text-xs text-mist">
          {activeTab === 'OPEN'
            ? 'Brak otwartych kuponów. Postaw zakład z oferty, aby pojawił się na liście.'
            : 'Brak rozliczonych kuponów w historii.'}
        </div>
      ) : (
        <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
          {displayedSlips.map((slip) => {
            const status = normalizeSlipStatus(slip.status);
            const type = normalizeSlipType(slip.type);
            const quote = quotes[slip.id];
            const isBusy = busySlipId === slip.id;

            return (
              <div
                key={slip.id}
                className="bg-card border border-dusk-plum rounded-xl p-4 flex flex-col justify-between gap-3 shadow-md shadow-black/40"
              >
                <div className="space-y-3">
                  <div className="flex items-center justify-between gap-2 border-b border-dusk-plum pb-2.5">
                    <div className="flex items-center gap-2">
                      <span className="text-[11px] font-bold px-2 py-0.5 rounded bg-surface text-purple-200 border border-dusk-plum">
                        {type}
                      </span>
                      <span className="text-[11px] text-mist font-mono">
                        #{slip.id.slice(0, 8)}
                      </span>
                    </div>

                    <SlipStatusBadge status={status} />
                  </div>

                  <div className="text-[11px] text-mist">
                    Zawarto: {new Date(slip.createdAt).toLocaleString('pl-PL')}
                  </div>

                  <div className="space-y-2">
                    {slip.items?.map((item) => {
                      const selStatus = normalizeSelectionStatus(item.status);
                      return (
                        <div
                          key={item.id}
                          className="bg-surface border border-dusk-plum/80 rounded-lg p-2.5 text-xs flex items-start justify-between gap-2"
                        >
                          <div className="min-w-0">
                            <div className="font-semibold text-white truncate">
                              {item.eventName}
                            </div>
                            <div className="text-[11px] text-mist">
                              {item.marketName} • Typ:{' '}
                              <strong className="text-purple-300">
                                {item.selectionName}
                              </strong>
                            </div>
                          </div>

                          <div className="flex flex-col items-end shrink-0 gap-1">
                            <span className="font-bold text-white tabular-nums">
                              @ {Number(item.lockedOdds).toFixed(2)}
                            </span>
                            <SelectionStatusBadge status={selStatus} />
                          </div>
                        </div>
                      );
                    })}
                  </div>
                </div>

                <div className="border-t border-dusk-plum pt-3 space-y-2.5 text-xs">
                  <div className="grid grid-cols-3 gap-2 bg-surface border border-dusk-plum rounded-lg p-2.5">
                    <div>
                      <div className="text-[10px] text-mist">Stawka brutto</div>
                      <div className="font-bold text-white tabular-nums">
                        {Number(slip.grossStake).toFixed(2)} PLN
                      </div>
                    </div>
                    <div>
                      <div className="text-[10px] text-mist">Kurs całk.</div>
                      <div className="font-bold text-white tabular-nums">
                        {Number(slip.totalOdds).toFixed(2)}
                      </div>
                    </div>
                    <div className="text-right">
                      <div className="text-[10px] text-mist">
                        {status === 'Open' ? 'Ewk. wygrana' : 'Wypłacono'}
                      </div>
                      <div className="font-bold text-purple-200 tabular-nums">
                        {Number(
                          status === 'Open'
                            ? slip.potentialPayout
                            : (slip.settledPayout ?? 0)
                        ).toFixed(2)}{' '}
                        PLN
                      </div>
                    </div>
                  </div>

                  {status === 'Open' && (
                    <div className="space-y-2">
                      {quote && !quote.isAvailable && (
                        <div className="text-[11px] text-amber-300 bg-amber-950/50 border border-amber-500/40 rounded-lg px-2.5 py-1.5">
                          {quote.message || 'Cash-out aktualnie niedostępny.'}
                        </div>
                      )}

                      <div className="flex items-center gap-2">
                        <button
                          onClick={() => handleCheckCashout(slip.id)}
                          disabled={isBusy}
                          className="flex-1 py-2 px-3 rounded-lg font-semibold bg-surface hover:bg-indigo-slate text-white border border-dusk-plum transition cursor-pointer disabled:opacity-50"
                        >
                          {isBusy ? 'Sprawdzanie...' : 'Sprawdź Cash-out'}
                        </button>

                        {quote && quote.isAvailable && (
                          <button
                            onClick={() => handleExecuteCashout(slip.id)}
                            disabled={isBusy}
                            className="flex-1 py-2 px-3 rounded-lg font-bold bg-emerald-600 hover:bg-emerald-500 text-white border border-emerald-400 transition cursor-pointer disabled:opacity-50 inline-flex items-center justify-center gap-1.5"
                          >
                            <Banknote className="w-4 h-4" />
                            Wypłać {quote.amount.toFixed(2)} PLN
                          </button>
                        )}
                      </div>
                    </div>
                  )}
                </div>
              </div>
            );
          })}
        </div>
      )}
    </div>
  );
}

function SlipStatusBadge({ status }: { status: NormalizedSlipStatus }) {
  const styles: Record<NormalizedSlipStatus, string> = {
    Open: 'bg-amber-950/70 text-amber-300 border-amber-500/40',
    Won: 'bg-emerald-950/70 text-emerald-300 border-emerald-500/40',
    Lost: 'bg-rose-950/70 text-rose-300 border-rose-500/40',
    Void: 'bg-surface text-mist border-dusk-plum',
    CashedOut: 'bg-sky-950/70 text-sky-300 border-sky-500/40',
  };

  const labels: Record<NormalizedSlipStatus, string> = {
    Open: 'Otwarty (OPEN)',
    Won: 'Wygrany (WON)',
    Lost: 'Przegrany (LOST)',
    Void: 'Zwrot (VOID)',
    CashedOut: 'Cash-out',
  };

  return (
    <span className={`text-[11px] font-semibold px-2 py-0.5 rounded-full border ${styles[status]}`}>
      {labels[status]}
    </span>
  );
}

function SelectionStatusBadge({ status }: { status: NormalizedSelectionStatus }) {
  const styles: Record<NormalizedSelectionStatus, string> = {
    Pending: 'text-amber-300 bg-amber-950/50 border-amber-500/30',
    Won: 'text-emerald-300 bg-emerald-950/50 border-emerald-500/30',
    Lost: 'text-rose-300 bg-rose-950/50 border-rose-500/30',
    Void: 'text-mist bg-abyss border-dusk-plum',
  };

  return (
    <span className={`text-[10px] font-semibold px-1.5 py-0.5 rounded border ${styles[status]}`}>
      {status}
    </span>
  );
}