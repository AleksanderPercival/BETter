import { useCallback, useEffect, useState } from 'react';
import {
  AlertCircle,
  ArrowDownLeft,
  ArrowUpRight,
  CheckCircle2,
  History,
  Lock,
  ShieldCheck,
  SlidersHorizontal,
  Wallet,
  X,
} from 'lucide-react';
import {
  formatTransactionType,
  type LedgerEntryDto,
  type WalletState,
} from '../types/betting';

interface WalletModalProps {
  isOpen: boolean;
  onClose: () => void;
  wallet: WalletState;
  isBackendConnected: boolean;
  onWalletUpdated: (wallet: Partial<WalletState>) => void;
  onQuickDeposit: (amount: number) => Promise<{ ok: boolean; error?: string }>;
}

export function WalletModal({
  isOpen,
  onClose,
  wallet,
  isBackendConnected,
  onWalletUpdated,
  onQuickDeposit,
}: WalletModalProps) {
  const [tab, setTab] = useState<'TRANSFER' | 'LEDGER' | 'LIMITS'>('TRANSFER');
  const [depositInput, setDepositInput] = useState<string>('100');
  const [withdrawInput, setWithdrawInput] = useState<string>('50');
  const [isProcessing, setIsProcessing] = useState<boolean>(false);

  const [ledger, setLedger] = useState<LedgerEntryDto[]>([]);
  const [ledgerLoaded, setLedgerLoaded] = useState<boolean>(false);
  const [isRefreshingLedger, setIsRefreshingLedger] = useState<boolean>(false);

  const [dailyDepositLimit, setDailyDepositLimit] = useState<string>('1000');
  const [singleDepositMaxLimit, setSingleDepositMaxLimit] = useState<string>('500');
  const [maxSingleStakeLimit, setMaxSingleStakeLimit] = useState<string>('250');

  const [statusMsg, setStatusMsg] = useState<{
    type: 'success' | 'error';
    text: string;
  } | null>(null);

  useEffect(() => {
    if (!isOpen || tab !== 'LEDGER' || !isBackendConnected) {
      return;
    }

    let cancelled = false;

    fetch('/api/wallet/ledger')
      .then(async (response) => {
        if (!response.ok) {
          throw new Error(`HTTP ${response.status}`);
        }
        const data: LedgerEntryDto[] = await response.json();
        if (!cancelled) {
          setLedger(Array.isArray(data) ? data : []);
          setLedgerLoaded(true);
        }
      })
      .catch(() => {
        if (!cancelled) {
          setStatusMsg({
            type: 'error',
            text: 'Nie udało się pobrać historii operacji z GET /api/wallet/ledger.',
          });
          setLedgerLoaded(true);
        }
      });

    return () => {
      cancelled = true;
    };
  }, [isOpen, tab, isBackendConnected]);

  useEffect(() => {
    if (!isOpen || tab !== 'LIMITS' || !isBackendConnected) {
      return;
    }

    let cancelled = false;

    fetch('/api/wallet/limits')
      .then(async (response) => {
        if (!response.ok) {
          return;
        }
        const data = await response.json().catch(() => null);
        if (!cancelled && data) {
          setDailyDepositLimit(
            data.dailyDepositLimit !== null && data.dailyDepositLimit !== undefined
              ? String(data.dailyDepositLimit)
              : ''
          );
          setSingleDepositMaxLimit(
            data.singleDepositMaxLimit !== null &&
              data.singleDepositMaxLimit !== undefined
              ? String(data.singleDepositMaxLimit)
              : ''
          );
          setMaxSingleStakeLimit(
            data.maxSingleStakeLimit !== null && data.maxSingleStakeLimit !== undefined
              ? String(data.maxSingleStakeLimit)
              : ''
          );
        }
      })
      .catch(() => {
        // Zachowujemy bieżące wartości formularza, gdy endpoint GET /api/wallet/limits nie jest jeszcze dostępny
      });

    return () => {
      cancelled = true;
    };
  }, [isOpen, tab, isBackendConnected]);

  const handleManualRefreshLedger = useCallback(async () => {
    if (!isBackendConnected) {
      return;
    }

    setIsRefreshingLedger(true);
    setStatusMsg(null);
    try {
      const response = await fetch('/api/wallet/ledger');
      if (!response.ok) {
        throw new Error(`HTTP ${response.status}`);
      }
      const data: LedgerEntryDto[] = await response.json();
      setLedger(Array.isArray(data) ? data : []);
      setLedgerLoaded(true);
    } catch {
      setStatusMsg({
        type: 'error',
        text: 'Nie udało się pobrać historii operacji z GET /api/wallet/ledger.',
      });
    } finally {
      setIsRefreshingLedger(false);
    }
  }, [isBackendConnected]);

  if (!isOpen) {
    return null;
  }

  const isLedgerLoading =
    isRefreshingLedger || (isBackendConnected && !ledgerLoaded);

  const handleDepositSubmit = async () => {
    setStatusMsg(null);
    const amount = parseFloat(depositInput);
    if (!amount || amount <= 0) {
      setStatusMsg({ type: 'error', text: 'Kwota depozytu musi być większa od 0 PLN.' });
      return;
    }

    setIsProcessing(true);
    try {
      const result = await onQuickDeposit(amount);
      if (!result.ok) {
        setStatusMsg({
          type: 'error',
          text:
            result.error ??
            'Nie udało się zrealizować depozytu na Saldzie dostępnym.',
        });
        return;
      }

      setLedgerLoaded(false);
      setStatusMsg({
        type: 'success',
        text: `Doładowano saldo dostępne o +${amount.toFixed(2)} PLN.`,
      });
    } finally {
      setIsProcessing(false);
    }
  };

  const handleWithdrawSubmit = async () => {
    setStatusMsg(null);
    const amount = parseFloat(withdrawInput);
    if (!amount || amount <= 0) {
      setStatusMsg({ type: 'error', text: 'Kwota wypłaty musi być większa od 0 PLN.' });
      return;
    }

    if (amount > wallet.availableBalance) {
      setStatusMsg({
        type: 'error',
        text: 'Brak wystarczających środków na Saldzie dostępnym. Środki zamrożone i bonusowe są wyłączone z wypłat (PU-03).',
      });
      return;
    }

    if (!isBackendConnected) {
      onWalletUpdated({
        availableBalance: Number((wallet.availableBalance - amount).toFixed(2)),
      });
      setStatusMsg({
        type: 'success',
        text: `Wypłacono ${amount.toFixed(2)} PLN (tryb mock).`,
      });
      return;
    }

    setIsProcessing(true);
    try {
      const response = await fetch('/api/wallet/withdraw', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ amount }),
      });

      const payload = await response.json().catch(() => null);

      if (!response.ok) {
        setStatusMsg({
          type: 'error',
          text:
            payload?.error ??
            `Odmowa wypłaty przez serwer (HTTP ${response.status}).`,
        });
        return;
      }

      if (payload && typeof payload.availableBalance === 'number') {
        onWalletUpdated({
          availableBalance: payload.availableBalance,
          frozenBalance:
            typeof payload.frozenBalance === 'number'
              ? payload.frozenBalance
              : wallet.frozenBalance,
          bonusBalance:
            typeof payload.bonusBalance === 'number'
              ? payload.bonusBalance
              : wallet.bonusBalance,
        });
      }

      setLedgerLoaded(false);
      setStatusMsg({
        type: 'success',
        text: `Wypłacono ${amount.toFixed(2)} PLN z Salda dostępnego (POST /api/wallet/withdraw).`,
      });
    } catch {
      setStatusMsg({
        type: 'error',
        text: 'Błąd połączenia z serwerem podczas wypłaty.',
      });
    } finally {
      setIsProcessing(false);
    }
  };

  const handleSaveLimits = async () => {
    setStatusMsg(null);

    const parseOptionalLimit = (val: string): number | null => {
      const trimmed = val.trim();
      if (!trimmed) return null;
      const num = parseFloat(trimmed);
      return Number.isFinite(num) && num > 0 ? num : null;
    };

    const body = {
      dailyDepositLimit: parseOptionalLimit(dailyDepositLimit),
      singleDepositMaxLimit: parseOptionalLimit(singleDepositMaxLimit),
      maxSingleStakeLimit: parseOptionalLimit(maxSingleStakeLimit),
    };

    if (!isBackendConnected) {
      setStatusMsg({
        type: 'success',
        text: 'Zapisano limity odpowiedzialnej gry lokalnie (tryb mock).',
      });
      return;
    }

    setIsProcessing(true);
    try {
      const response = await fetch('/api/wallet/limits', {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(body),
      });

      const payload = await response.json().catch(() => null);

      if (!response.ok) {
        setStatusMsg({
          type: 'error',
          text:
            payload?.error ??
            `Nie udało się zapisać limitów (HTTP ${response.status}).`,
        });
        return;
      }

      setStatusMsg({
        type: 'success',
        text: 'Zaktualizowano limity odpowiedzialnej gry (PUT /api/wallet/limits).',
      });
    } catch {
      setStatusMsg({
        type: 'error',
        text: 'Błąd połączenia podczas aktualizacji limitów.',
      });
    } finally {
      setIsProcessing(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 bg-black/75 backdrop-blur-sm flex items-center justify-center p-4">
      <div className="bg-card border border-dusk-plum rounded-2xl max-w-3xl w-full shadow-2xl shadow-black overflow-hidden">
        <div className="flex items-center justify-between px-5 py-4 border-b border-dusk-plum bg-surface/60">
          <div className="flex items-center gap-2.5">
            <Wallet className="w-5 h-5 text-purple-300" />
            <div>
              <h2 className="text-base font-bold text-white">
                Portfel gracza (BETter.Wallet)
              </h2>
              <p className="text-[11px] text-mist">
                Izolacja 3 subkont, Immutable Ledger (PU-05) oraz limity odpowiedzialnej gry
              </p>
            </div>
          </div>

          <button
            onClick={onClose}
            aria-label="Zamknij modal portfela"
            className="text-mist hover:text-white p-1.5 rounded-lg hover:bg-indigo-slate transition cursor-pointer"
          >
            <X className="w-5 h-5" />
          </button>
        </div>

        <div className="grid grid-cols-1 sm:grid-cols-3 gap-3 p-4 bg-abyss/60 border-b border-dusk-plum">
          <div className="bg-surface border border-emerald-500/30 rounded-xl p-3">
            <div className="text-[10px] uppercase tracking-wider text-emerald-300 flex items-center justify-between">
              <span>Saldo dostępne (Do wypłaty)</span>
              <ShieldCheck className="w-3.5 h-3.5" />
            </div>
            <div className="text-lg font-bold text-white tabular-nums mt-1">
              {wallet.availableBalance.toFixed(2)} PLN
            </div>
          </div>

          <div className="bg-surface border border-dusk-plum rounded-xl p-3">
            <div className="text-[10px] uppercase tracking-wider text-amber-400 flex items-center justify-between">
              <span>Saldo zamrożone (Hold)</span>
              <Lock className="w-3.5 h-3.5" />
            </div>
            <div className="text-lg font-bold text-amber-400 tabular-nums mt-1">
              {wallet.frozenBalance.toFixed(2)} PLN
            </div>
          </div>

          <div className="bg-surface border border-dusk-plum rounded-xl p-3">
            <div className="text-[10px] uppercase tracking-wider text-sky-400 flex items-center justify-between">
              <span>Saldo bonusowe (Zablokowane)</span>
              <Lock className="w-3.5 h-3.5" />
            </div>
            <div className="text-lg font-bold text-sky-300 tabular-nums mt-1">
              {wallet.bonusBalance.toFixed(2)} PLN
            </div>
          </div>
        </div>

        <div className="flex items-center gap-2 px-5 pt-3 border-b border-dusk-plum">
          <button
            onClick={() => {
              setTab('TRANSFER');
              setStatusMsg(null);
            }}
            className={`px-3.5 py-2 text-xs font-semibold border-b-2 transition cursor-pointer flex items-center gap-1.5 ${
              tab === 'TRANSFER'
                ? 'border-royal-border text-white'
                : 'border-transparent text-mist hover:text-white'
            }`}
          >
            <ArrowUpRight className="w-3.5 h-3.5" />
            Wpłata / Wypłata
          </button>

          <button
            onClick={() => {
              setTab('LEDGER');
              setStatusMsg(null);
            }}
            className={`px-3.5 py-2 text-xs font-semibold border-b-2 transition cursor-pointer flex items-center gap-1.5 ${
              tab === 'LEDGER'
                ? 'border-royal-border text-white'
                : 'border-transparent text-mist hover:text-white'
            }`}
          >
            <History className="w-3.5 h-3.5" />
            Historia Ledger
          </button>

          <button
            onClick={() => {
              setTab('LIMITS');
              setStatusMsg(null);
            }}
            className={`px-3.5 py-2 text-xs font-semibold border-b-2 transition cursor-pointer flex items-center gap-1.5 ${
              tab === 'LIMITS'
                ? 'border-royal-border text-white'
                : 'border-transparent text-mist hover:text-white'
            }`}
          >
            <SlidersHorizontal className="w-3.5 h-3.5" />
            Limity gry
          </button>
        </div>

        <div className="p-5 space-y-4 max-h-[65vh] overflow-y-auto">
          {statusMsg && (
            <div
              className={`p-3 rounded-xl text-xs flex items-start gap-2 border ${
                statusMsg.type === 'success'
                  ? 'bg-royal/70 text-white border-royal-border'
                  : 'bg-rose-950/80 text-rose-200 border-rose-500/50'
              }`}
            >
              {statusMsg.type === 'success' ? (
                <CheckCircle2 className="w-4 h-4 shrink-0 mt-0.5 text-purple-200" />
              ) : (
                <AlertCircle className="w-4 h-4 shrink-0 mt-0.5 text-rose-300" />
              )}
              <span>{statusMsg.text}</span>
            </div>
          )}

          {tab === 'TRANSFER' && (
            <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
              <div className="bg-surface border border-dusk-plum rounded-xl p-4 space-y-3">
                <div className="flex items-center gap-2 text-sm font-semibold text-white">
                  <ArrowDownLeft className="w-4 h-4 text-emerald-400" />
                  Wpłata depozytu
                </div>
                <p className="text-[11px] text-mist">
                  Autoryzacja przez bramkę płatności (AK-04) i zapis wpisu w rejestrze
                  Ledger.
                </p>
                <div>
                  <label className="block text-xs text-mist mb-1">Kwota (PLN)</label>
                  <input
                    type="number"
                    min="1"
                    step="10"
                    value={depositInput}
                    onChange={(e) => setDepositInput(e.target.value)}
                    className="w-full bg-abyss border border-dusk-plum rounded-lg px-3 py-2 text-sm font-bold text-white tabular-nums"
                  />
                </div>
                <button
                  onClick={handleDepositSubmit}
                  disabled={isProcessing}
                  className="w-full py-2 px-4 rounded-lg text-xs font-bold bg-royal hover:bg-royal-hover text-white border border-royal-border transition cursor-pointer disabled:opacity-50"
                >
                  Wpłać środki (POST /api/wallet/deposit)
                </button>
              </div>

              <div className="bg-surface border border-dusk-plum rounded-xl p-4 space-y-3">
                <div className="flex items-center gap-2 text-sm font-semibold text-white">
                  <ArrowUpRight className="w-4 h-4 text-amber-400" />
                  Wypłata środków
                </div>
                <p className="text-[11px] text-mist">
                  Wypłata możliwa wyłącznie z <strong>Salda dostępnego</strong> (PU-03 /
                  EnsureCanWithdraw).
                </p>
                <div>
                  <label className="block text-xs text-mist mb-1">Kwota (PLN)</label>
                  <input
                    type="number"
                    min="1"
                    step="10"
                    value={withdrawInput}
                    onChange={(e) => setWithdrawInput(e.target.value)}
                    className="w-full bg-abyss border border-dusk-plum rounded-lg px-3 py-2 text-sm font-bold text-white tabular-nums"
                  />
                </div>
                <button
                  onClick={handleWithdrawSubmit}
                  disabled={isProcessing}
                  className="w-full py-2 px-4 rounded-lg text-xs font-bold bg-indigo-slate hover:bg-royal/70 text-white border border-dusk-plum transition cursor-pointer disabled:opacity-50"
                >
                  Wypłać na konto (POST /api/wallet/withdraw)
                </button>
              </div>
            </div>
          )}

          {tab === 'LEDGER' && (
            <div className="space-y-3">
              <div className="flex items-center justify-between text-xs text-mist">
                <span>Niemodyfikowalny rejestr audytowy (GET /api/wallet/ledger)</span>
                <button
                  onClick={handleManualRefreshLedger}
                  className="text-purple-300 hover:text-white underline cursor-pointer"
                >
                  Odśwież
                </button>
              </div>

              {!isBackendConnected ? (
                <div className="text-xs text-mist bg-surface border border-dusk-plum rounded-xl p-6 text-center">
                  Historia Ledger wymaga połączenia z bazą danych PostgreSQL.
                </div>
              ) : isLedgerLoading ? (
                <div className="text-xs text-mist bg-surface border border-dusk-plum rounded-xl p-6 text-center">
                  Ładowanie wpisów LedgerEntry...
                </div>
              ) : ledger.length === 0 ? (
                <div className="text-xs text-mist bg-surface border border-dusk-plum rounded-xl p-6 text-center">
                  Brak zapisanych wpisów w rejestrze transakcji.
                </div>
              ) : (
                <div className="overflow-x-auto border border-dusk-plum rounded-xl">
                  <table className="w-full text-left text-xs">
                    <thead className="bg-surface text-mist border-b border-dusk-plum">
                      <tr>
                        <th className="px-3 py-2">Data</th>
                        <th className="px-3 py-2">Typ</th>
                        <th className="px-3 py-2 text-right">Kwota</th>
                        <th className="px-3 py-2 text-right">Dostępne po</th>
                        <th className="px-3 py-2 text-right">Hold po</th>
                        <th className="px-3 py-2">Opis</th>
                      </tr>
                    </thead>
                    <tbody className="divide-y divide-dusk-plum/60">
                      {ledger.map((entry) => (
                        <tr key={entry.id} className="hover:bg-surface/50">
                          <td className="px-3 py-2 text-mist whitespace-nowrap">
                            {new Date(entry.createdAt).toLocaleString('pl-PL')}
                          </td>
                          <td className="px-3 py-2 font-semibold text-purple-200 whitespace-nowrap">
                            {formatTransactionType(entry.type)}
                          </td>
                          <td className="px-3 py-2 text-right font-bold tabular-nums whitespace-nowrap">
                            {Number(entry.amount).toFixed(2)} PLN
                          </td>
                          <td className="px-3 py-2 text-right tabular-nums text-white whitespace-nowrap">
                            {Number(entry.availableBalanceAfter).toFixed(2)} PLN
                          </td>
                          <td className="px-3 py-2 text-right tabular-nums text-amber-300 whitespace-nowrap">
                            {Number(entry.frozenBalanceAfter).toFixed(2)} PLN
                          </td>
                          <td className="px-3 py-2 text-mist">{entry.description}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          )}

          {tab === 'LIMITS' && (
            <div className="bg-surface border border-dusk-plum rounded-xl p-4 space-y-4">
              <div className="text-xs text-mist">
                Konfiguracja limitów odpowiedzialnej gry w encji{' '}
                <code className="text-purple-300">BettingLimits</code> (pozostaw puste,
                aby wyłączyć dany limit).
              </div>

              <div className="grid grid-cols-1 sm:grid-cols-3 gap-3">
                <div>
                  <label className="block text-[11px] text-mist mb-1">
                    Dzienny limit wpłat (PLN)
                  </label>
                  <input
                    type="number"
                    min="0"
                    placeholder="Brak limitu"
                    value={dailyDepositLimit}
                    onChange={(e) => setDailyDepositLimit(e.target.value)}
                    className="w-full bg-abyss border border-dusk-plum rounded-lg px-3 py-2 text-sm font-bold text-white tabular-nums"
                  />
                </div>

                <div>
                  <label className="block text-[11px] text-mist mb-1">
                    Max pojedyncza wpłata (PLN)
                  </label>
                  <input
                    type="number"
                    min="0"
                    placeholder="Brak limitu"
                    value={singleDepositMaxLimit}
                    onChange={(e) => setSingleDepositMaxLimit(e.target.value)}
                    className="w-full bg-abyss border border-dusk-plum rounded-lg px-3 py-2 text-sm font-bold text-white tabular-nums"
                  />
                </div>

                <div>
                  <label className="block text-[11px] text-mist mb-1">
                    Max stawka zakładu (PLN)
                  </label>
                  <input
                    type="number"
                    min="0"
                    placeholder="Brak limitu"
                    value={maxSingleStakeLimit}
                    onChange={(e) => setMaxSingleStakeLimit(e.target.value)}
                    className="w-full bg-abyss border border-dusk-plum rounded-lg px-3 py-2 text-sm font-bold text-white tabular-nums"
                  />
                </div>
              </div>

              <button
                onClick={handleSaveLimits}
                disabled={isProcessing}
                className="py-2 px-4 rounded-lg text-xs font-bold bg-royal hover:bg-royal-hover text-white border border-royal-border transition cursor-pointer disabled:opacity-50"
              >
                Zapisz limity (PUT /api/wallet/limits)
              </button>
            </div>
          )}
        </div>
      </div>
    </div>
  );
}