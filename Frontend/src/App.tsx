import { useCallback, useEffect, useRef, useState } from 'react';
import {
  AlertCircle,
  CheckCircle2,
  FlaskConical,
  Gift,
  LayoutGrid,
  Lock,
  PlusCircle,
  Radio,
  Receipt,
  ShieldAlert,
  Trash2,
  Trophy,
  Wallet,
  Wifi,
  WifiOff,
} from 'lucide-react';
import { DemoSimulatorModal } from './components/DemoSimulatorModal';
import { MyBetsView } from './components/MyBetsView';
import { WalletModal } from './components/WalletModal';
import {
  useLiveHub,
  type EventUpdatedPayload,
  type MarketSuspensionChangedPayload,
  type OddsUpdatedPayload,
  type SlipSettledPayload,
} from './hooks/useLiveHub';
import type {
  BetSlipItem,
  Market,
  SelectionItem,
  SlipType,
  SportEvent,
  UserBetSlipDto,
  UserBetSlipItemDto,
  WalletState,
} from './types/betting';

const TAX_MULTIPLIER = 0.88; // Ustawowy podatek 12% (PU-07 / CouponCalculator)
const MAX_AKO_SELECTIONS = 30;

const FALLBACK_EVENTS: SportEvent[] = [
  {
    id: 'se-101',
    league: 'PKO BP Ekstraklasa',
    startTime: 'Dziś, 18:00',
    homeTeam: 'Górnik Zabrze',
    awayTeam: 'Legia Warszawa',
    markets: [
      {
        id: 'mkt-101-1x2',
        name: '1X2',
        selections: [
          { id: 'sel-101-1', name: '1', odds: 2.65 },
          { id: 'sel-101-x', name: 'X', odds: 3.3 },
          { id: 'sel-101-2', name: '2', odds: 2.55 },
        ],
      },
    ],
  },
  {
    id: 'se-102',
    league: 'PKO BP Ekstraklasa',
    startTime: 'Dziś, 20:30',
    homeTeam: 'Lech Poznań',
    awayTeam: 'Raków Częstochowa',
    markets: [
      {
        id: 'mkt-102-1x2',
        name: '1X2',
        selections: [
          { id: 'sel-102-1', name: '1', odds: 2.2 },
          { id: 'sel-102-x', name: 'X', odds: 3.25 },
          { id: 'sel-102-2', name: '2', odds: 3.15 },
        ],
      },
    ],
  },
  {
    id: 'se-103',
    league: 'Premier League',
    startTime: 'Jutro, 16:00',
    homeTeam: 'Arsenal',
    awayTeam: 'Liverpool',
    markets: [
      {
        id: 'mkt-103-1x2',
        name: '1X2',
        selections: [
          { id: 'sel-103-1', name: '1', odds: 2.4 },
          { id: 'sel-103-x', name: 'X', odds: 3.5 },
          { id: 'sel-103-2', name: '2', odds: 2.8 },
        ],
      },
    ],
  },
  {
    id: 'se-104',
    league: 'Premier League',
    startTime: 'LIVE 64’',
    homeTeam: 'Manchester City',
    awayTeam: 'Aston Villa',
    isLive: true,
    homeScore: 1,
    awayScore: 1,
    markets: [
      {
        id: 'mkt-104-1x2',
        name: '1X2 (Analiza VAR)',
        isSuspended: true,
        selections: [
          { id: 'sel-104-1', name: '1', odds: 1.55 },
          { id: 'sel-104-x', name: 'X', odds: 4.3 },
          { id: 'sel-104-2', name: '2', odds: 5.4 },
        ],
      },
    ],
  },
  {
    id: 'se-105',
    league: 'UEFA Champions League',
    startTime: 'Środa, 21:00',
    homeTeam: 'Real Madryt',
    awayTeam: 'Bayern Monachium',
    markets: [
      {
        id: 'mkt-105-1x2',
        name: '1X2',
        selections: [
          { id: 'sel-105-1', name: '1', odds: 2.1 },
          { id: 'sel-105-x', name: 'X', odds: 3.65 },
          { id: 'sel-105-2', name: '2', odds: 3.25 },
        ],
      },
    ],
  },
];

export function App() {
  const [wallet, setWallet] = useState<WalletState>({
    availableBalance: 1000.0,
    frozenBalance: 0.0,
    bonusBalance: 50.0,
  });

  const [activeView, setActiveView] = useState<'OFFER' | 'MY_BETS'>('OFFER');
  const [isWalletModalOpen, setIsWalletModalOpen] = useState<boolean>(false);
  const [isDemoModalOpen, setIsDemoModalOpen] = useState<boolean>(false);
  const [slipsRefreshTrigger, setSlipsRefreshTrigger] = useState<number>(0);
  const [mockSlips, setMockSlips] = useState<UserBetSlipDto[]>([]);

  const [events, setEvents] = useState<SportEvent[]>([]);
  const eventsRef = useRef<SportEvent[]>([]);
  const [selectedLeague, setSelectedLeague] = useState<string>('Wszystkie');
  const [isLoading, setIsLoading] = useState<boolean>(true);
  const [isBackendConnected, setIsBackendConnected] = useState<boolean>(false);
  const [oddsFlash, setOddsFlash] = useState<Record<string, 'up' | 'down'>>({});
  const flashTimersRef = useRef<Record<string, number>>({});

  const [slipItems, setSlipItems] = useState<BetSlipItem[]>([]);
  const [grossStakeInput, setGrossStakeInput] = useState<string>('50');
  const [serverCalc, setServerCalc] = useState<{
    netStake: number;
    totalOdds: number;
    potentialPayout: number;
    isWithinLimits: boolean;
    validationError: string | null;
  } | null>(null);
  const [isSubmitting, setIsSubmitting] = useState<boolean>(false);
  const [feedback, setFeedback] = useState<{
    type: 'success' | 'error';
    text: string;
  } | null>(null);

  const handleWalletPartialUpdate = useCallback((patch: Partial<WalletState>) => {
    setWallet((prev) => ({
      availableBalance:
        typeof patch.availableBalance === 'number'
          ? patch.availableBalance
          : prev.availableBalance,
      frozenBalance:
        typeof patch.frozenBalance === 'number'
          ? patch.frozenBalance
          : prev.frozenBalance,
      bonusBalance:
        typeof patch.bonusBalance === 'number'
          ? patch.bonusBalance
          : prev.bonusBalance,
    }));
  }, []);

  const refreshWallet = useCallback(async () => {
    try {
      const walletResponse = await fetch('/api/wallet');
      if (!walletResponse.ok) return;

      const walletData = await walletResponse.json();
      if (typeof walletData.availableBalance === 'number') {
        handleWalletPartialUpdate({
          availableBalance: walletData.availableBalance,
          frozenBalance: walletData.frozenBalance,
          bonusBalance: walletData.bonusBalance,
        });
      }
    } catch {
      // Ignorujemy pojedynczy błąd odświeżenia salda w tle
    }
  }, [handleWalletPartialUpdate]);

  useEffect(() => {
    const loadInitialData = async () => {
      try {
        const [eventsResponse, walletResponse] = await Promise.all([
          fetch('/api/events'),
          fetch('/api/wallet'),
        ]);

        if (!eventsResponse.ok) {
          throw new Error(`HTTP ${eventsResponse.status}`);
        }

        const eventsData: SportEvent[] = await eventsResponse.json();
        setEvents(eventsData);

        if (walletResponse.ok) {
          const walletData = await walletResponse.json();
          if (typeof walletData.availableBalance === 'number') {
            setWallet({
              availableBalance: walletData.availableBalance,
              frozenBalance:
                typeof walletData.frozenBalance === 'number'
                  ? walletData.frozenBalance
                  : 0,
              bonusBalance:
                typeof walletData.bonusBalance === 'number'
                  ? walletData.bonusBalance
                  : 0,
            });
          }
        }

        setIsBackendConnected(true);
      } catch {
        setEvents(FALLBACK_EVENTS);
        setIsBackendConnected(false);
      } finally {
        setIsLoading(false);
      }
    };

    loadInitialData();

    const timers = flashTimersRef.current;
    return () => {
      Object.values(timers).forEach((timerId) => window.clearTimeout(timerId));
    };
  }, []);

  useEffect(() => {
    eventsRef.current = events;
  }, [events]);

  const triggerOddsFlash = useCallback((selectionId: string, direction: 'up' | 'down') => {
    setOddsFlash((prev) => ({ ...prev, [selectionId]: direction }));

    if (flashTimersRef.current[selectionId]) {
      window.clearTimeout(flashTimersRef.current[selectionId]);
    }

    flashTimersRef.current[selectionId] = window.setTimeout(() => {
      setOddsFlash((prev) => {
        const next = { ...prev };
        delete next[selectionId];
        return next;
      });
      delete flashTimersRef.current[selectionId];
    }, 1800);
  }, []);

  const handleOddsUpdated = useCallback(
    (payload: OddsUpdatedPayload) => {
      const nextOddsRaw = payload.newOdds ?? payload.odds;
      if (typeof nextOddsRaw !== 'number' || !payload.selectionId) return;

      const roundedNextOdds = Number(nextOddsRaw.toFixed(2));
      const targetEventId = payload.sportEventId ?? payload.eventId;

      let baselineOdds: number | undefined =
        typeof payload.oldOdds === 'number' ? payload.oldOdds : undefined;

      if (baselineOdds === undefined) {
        for (const ev of eventsRef.current) {
          if (targetEventId && ev.id !== targetEventId) continue;
          for (const mkt of ev.markets) {
            if (payload.marketId && mkt.id !== payload.marketId) continue;
            const found = mkt.selections.find((s) => s.id === payload.selectionId);
            if (found) {
              baselineOdds = found.odds;
              break;
            }
          }
          if (baselineOdds !== undefined) break;
        }
      }

      if (baselineOdds !== undefined) {
        if (roundedNextOdds > baselineOdds) {
          triggerOddsFlash(payload.selectionId, 'up');
        } else if (roundedNextOdds < baselineOdds) {
          triggerOddsFlash(payload.selectionId, 'down');
        }
      }

      setEvents((prevEvents) =>
        prevEvents.map((ev) => {
          if (targetEventId && ev.id !== targetEventId) return ev;

          return {
            ...ev,
            markets: ev.markets.map((mkt) => {
              if (payload.marketId && mkt.id !== payload.marketId) return mkt;

              return {
                ...mkt,
                selections: mkt.selections.map((sel) =>
                  sel.id === payload.selectionId
                    ? { ...sel, odds: roundedNextOdds }
                    : sel
                ),
              };
            }),
          };
        })
      );

      setSlipItems((prevItems) =>
        prevItems.map((item) =>
          item.selectionId === payload.selectionId
            ? { ...item, odds: roundedNextOdds }
            : item
        )
      );
    },
    [triggerOddsFlash]
  );

  const handleMarketSuspensionChanged = useCallback(
    (payload: MarketSuspensionChangedPayload) => {
      if (!payload.marketId) return;

      setEvents((prevEvents) =>
        prevEvents.map((ev) => {
          const targetEventId = payload.sportEventId ?? payload.eventId;
          if (targetEventId && ev.id !== targetEventId) return ev;

          return {
            ...ev,
            markets: ev.markets.map((mkt) =>
              mkt.id === payload.marketId
                ? { ...mkt, isSuspended: payload.isSuspended }
                : mkt
            ),
          };
        })
      );
    },
    []
  );

  const handleEventUpdated = useCallback((payload: EventUpdatedPayload) => {
    const targetId = payload.sportEventId ?? payload.id;
    if (!targetId) return;

    setEvents((prevEvents) =>
      prevEvents.map((ev) => {
        if (ev.id !== targetId) return ev;

        const nextStatus = payload.status ?? ev.status;
        const nextIsLive =
          typeof payload.isLive === 'boolean'
            ? payload.isLive
            : nextStatus
              ? nextStatus.toLowerCase() === 'live'
              : ev.isLive;
        const nextHomeScore =
          payload.homeScore !== undefined ? payload.homeScore : ev.homeScore;
        const nextAwayScore =
          payload.awayScore !== undefined ? payload.awayScore : ev.awayScore;

        let nextStartTime = payload.startTime ?? ev.startTime;
        if (!payload.startTime && nextIsLive) {
          nextStartTime =
            nextHomeScore !== null &&
            nextHomeScore !== undefined &&
            nextAwayScore !== null &&
            nextAwayScore !== undefined
              ? `LIVE • ${nextHomeScore}:${nextAwayScore}`
              : 'LIVE';
        } else if (
          !payload.startTime &&
          nextStatus &&
          ['final', 'canceled', 'postponed'].includes(nextStatus.toLowerCase())
        ) {
          nextStartTime =
            nextHomeScore !== null &&
            nextHomeScore !== undefined &&
            nextAwayScore !== null &&
            nextAwayScore !== undefined
              ? `${nextStatus.toUpperCase()} (${nextHomeScore}:${nextAwayScore})`
              : nextStatus.toUpperCase();
        }

        const shouldSuspendMarkets =
          nextStatus !== undefined &&
          ['final', 'canceled'].includes(nextStatus.toLowerCase());

        return {
          ...ev,
          status: nextStatus,
          isLive: nextIsLive,
          homeScore: nextHomeScore,
          awayScore: nextAwayScore,
          startTime: nextStartTime,
          markets: shouldSuspendMarkets
            ? ev.markets.map((m) => ({ ...m, isSuspended: true }))
            : ev.markets,
        };
      })
    );
  }, []);

  const handleSlipSettled = useCallback(
    (payload: SlipSettledPayload) => {
      if (isBackendConnected) {
        refreshWallet();
      }
      setSlipsRefreshTrigger((prev) => prev + 1);

      const payout = payload.settledPayout ?? payload.payout;
      const statusLabel = payload.status ?? 'Rozliczony';

      if (typeof payout === 'number' && payout > 0) {
        setFeedback({
          type: 'success',
          text: `Kupon rozliczony (${statusLabel})! Środki +${payout.toFixed(2)} PLN dopisane do salda.`,
        });
      } else {
        setFeedback({
          type: 'success',
          text: `Kupon rozliczony (status: ${statusLabel}). Saldo portfela zostało zaktualizowane.`,
        });
      }
    },
    [isBackendConnected, refreshWallet]
  );

  const liveHubStatus = useLiveHub({
    enabled: isBackendConnected,
    onOddsUpdated: handleOddsUpdated,
    onMarketSuspensionChanged: handleMarketSuspensionChanged,
    onEventUpdated: handleEventUpdated,
    onSlipSettled: handleSlipSettled,
  });

  const handleMockCashout = useCallback(
    (slipId: string, amount: number) => {
      const target = mockSlips.find((s) => s.id === slipId);
      if (!target || target.status !== 'Open') return;

      setMockSlips((prev) =>
        prev.map((s) =>
          s.id === slipId
            ? {
                ...s,
                status: 'CashedOut',
                settledPayout: amount,
                settledAt: new Date().toISOString(),
              }
            : s
        )
      );

      setWallet((prev) => ({
        ...prev,
        frozenBalance: Math.max(
          0,
          Number((prev.frozenBalance - target.grossStake).toFixed(2))
        ),
        availableBalance: Number((prev.availableBalance + amount).toFixed(2)),
      }));
    },
    [mockSlips]
  );

  // Lokalne fallbacki dla Panelu Symulatora (działają zarówno w trybie Mock, jak i gdy endpoint demo nie jest jeszcze na backendzie)
  const handleSimulateGoalLocal = useCallback(
    (eventId: string, side: 'home' | 'away') => {
      const target = events.find((e) => e.id === eventId);
      if (!target) return;

      const nextHome = (target.homeScore ?? 0) + (side === 'home' ? 1 : 0);
      const nextAway = (target.awayScore ?? 0) + (side === 'away' ? 1 : 0);

      handleEventUpdated({
        sportEventId: eventId,
        status: 'Live',
        isLive: true,
        homeScore: nextHome,
        awayScore: nextAway,
      });

      const primaryMarket = target.markets[0];
      primaryMarket?.selections.forEach((sel) => {
        const isScoringSide =
          (side === 'home' && sel.name === '1') ||
          (side === 'away' && sel.name === '2');
        const nextOdds = isScoringSide
          ? Math.max(1.12, Number((sel.odds * 0.78).toFixed(2)))
          : Number((sel.odds * 1.24).toFixed(2));

        handleOddsUpdated({
          sportEventId: eventId,
          marketId: primaryMarket.id,
          selectionId: sel.id,
          oldOdds: sel.odds,
          newOdds: nextOdds,
        });
      });
    },
    [events, handleEventUpdated, handleOddsUpdated]
  );

  const handleSimulateToggleSuspensionLocal = useCallback(
    (eventId: string) => {
      const target = events.find((e) => e.id === eventId);
      const primaryMarket = target?.markets[0];
      if (!primaryMarket) return;

      handleMarketSuspensionChanged({
        sportEventId: eventId,
        marketId: primaryMarket.id,
        isSuspended: !primaryMarket.isSuspended,
      });
    },
    [events, handleMarketSuspensionChanged]
  );

  const handleSimulateFinishLocal = useCallback(
    (eventId: string, action: 'finish' | 'cancel') => {
      const targetEvent = events.find((e) => e.id === eventId);
      const homeGoals = targetEvent?.homeScore ?? 0;
      const awayGoals = targetEvent?.awayScore ?? 0;
      const winningSelectionName =
        homeGoals > awayGoals ? '1' : awayGoals > homeGoals ? '2' : 'X';

      handleEventUpdated({
        sportEventId: eventId,
        status: action === 'finish' ? 'Final' : 'Canceled',
        isLive: false,
      });

      let totalReleasedHold = 0;
      let totalPayout = 0;
      let settledSlipsCount = 0;

      const updatedSlips = mockSlips.map((slip) => {
        if (slip.status !== 'Open') return slip;

        const hasMatchingEvent = slip.items.some((i) => i.sportEventId === eventId);
        if (!hasMatchingEvent) return slip;

        const updatedItems: UserBetSlipItemDto[] = slip.items.map((item) => {
          if (item.sportEventId !== eventId || item.status !== 'Pending') {
            return item;
          }

          if (action === 'cancel') {
            return { ...item, status: 'Void', effectiveOdds: 1.0 };
          }

          const isWinner =
            item.selectionName.trim().toUpperCase() === winningSelectionName;
          return {
            ...item,
            status: isWinner ? 'Won' : 'Lost',
            effectiveOdds: isWinner ? item.lockedOdds : 0,
          };
        });

        const anyLost = updatedItems.some((i) => i.status === 'Lost');
        const anyPending = updatedItems.some((i) => i.status === 'Pending');

        if (anyLost) {
          totalReleasedHold += slip.grossStake;
          settledSlipsCount += 1;
          return {
            ...slip,
            status: 'Lost',
            settledPayout: 0,
            settledAt: new Date().toISOString(),
            items: updatedItems,
          };
        }

        if (anyPending) {
          return { ...slip, items: updatedItems };
        }

        const allVoid = updatedItems.every((i) => i.status === 'Void');
        const effectiveTotalOdds = Number(
          updatedItems
            .reduce(
              (acc, item) =>
                acc * (item.status === 'Void' ? 1.0 : item.lockedOdds),
              1
            )
            .toFixed(4)
        );
        const payout = allVoid
          ? slip.grossStake
          : Number((slip.netStake * effectiveTotalOdds).toFixed(2));

        totalReleasedHold += slip.grossStake;
        totalPayout += payout;
        settledSlipsCount += 1;

        return {
          ...slip,
          status: allVoid ? 'Void' : 'Won',
          totalOdds: effectiveTotalOdds,
          settledPayout: payout,
          settledAt: new Date().toISOString(),
          items: updatedItems,
        };
      });

      if (settledSlipsCount > 0) {
        setMockSlips(updatedSlips);
        setWallet((prev) => ({
          ...prev,
          frozenBalance: Math.max(
            0,
            Number((prev.frozenBalance - totalReleasedHold).toFixed(2))
          ),
          availableBalance: Number((prev.availableBalance + totalPayout).toFixed(2)),
        }));

        handleSlipSettled({
          status: totalPayout > 0 ? (action === 'cancel' ? 'Void' : 'Won') : 'Lost',
          settledPayout: Number(totalPayout.toFixed(2)),
        });
      } else {
        handleSlipSettled({
          status: action === 'finish' ? 'Final' : 'Void',
        });
      }
    },
    [events, mockSlips, handleEventUpdated, handleSlipSettled]
  );

  const leagues = ['Wszystkie', ...Array.from(new Set(events.map((e) => e.league)))];
  const filteredEvents =
    selectedLeague === 'Wszystkie'
      ? events
      : events.filter((e) => e.league === selectedLeague);

  const handleToggleSelection = (
    sportEvent: SportEvent,
    market: Market,
    selection: SelectionItem
  ) => {
    setFeedback(null);

    if (market.isSuspended || selection.isSuspended) {
      return;
    }

    const existingFromSameEvent = slipItems.find(
      (item) => item.sportEventId === sportEvent.id
    );

    if (existingFromSameEvent && existingFromSameEvent.selectionId === selection.id) {
      setSlipItems((prev) =>
        prev.filter((item) => item.sportEventId !== sportEvent.id)
      );
      return;
    }

    if (existingFromSameEvent) {
      setFeedback({
        type: 'error',
        text: 'Blokada anty-korelacyjna (PU-08): nie można łączyć selekcji z tego samego meczu.',
      });
      return;
    }

    if (slipItems.length >= MAX_AKO_SELECTIONS) {
      setFeedback({
        type: 'error',
        text: `Osiągnięto maksymalny limit ${MAX_AKO_SELECTIONS} zdarzeń na kuponie AKO.`,
      });
      return;
    }

    setSlipItems((prev) => [
      ...prev,
      {
        sportEventId: sportEvent.id,
        marketId: market.id,
        selectionId: selection.id,
        matchName: `${sportEvent.homeTeam} – ${sportEvent.awayTeam}`,
        marketName: market.name,
        selectionName: selection.name,
        odds: selection.odds,
      },
    ]);
  };

  const handleRemoveItem = (sportEventId: string) => {
    setFeedback(null);
    setSlipItems((prev) => prev.filter((item) => item.sportEventId !== sportEventId));
  };

  const slipType: SlipType = slipItems.length > 1 ? 'AKO' : 'SOLO';
  const grossStake = parseFloat(grossStakeInput) || 0;
  const localNetStake = Number((grossStake * TAX_MULTIPLIER).toFixed(2));
  const localTotalOdds =
    slipItems.length > 0
      ? Number(slipItems.reduce((acc, item) => acc * item.odds, 1).toFixed(4))
      : 0;
  const localPotentialWin =
    slipItems.length > 0
      ? Number((localNetStake * localTotalOdds).toFixed(2))
      : 0;

  useEffect(() => {
    if (!isBackendConnected || slipItems.length === 0 || grossStake <= 0) {
      return;
    }

    const controller = new AbortController();
    const timer = window.setTimeout(async () => {
      try {
        const response = await fetch('/api/slips/calculate', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          signal: controller.signal,
          body: JSON.stringify({
            stake: grossStake,
            items: slipItems.map((item) => ({
              sportEventId: item.sportEventId,
              marketId: item.marketId,
              selectionId: item.selectionId,
              odds: item.odds,
            })),
          }),
        });

        if (response.ok) {
          const calc = await response.json();
          setServerCalc({
            netStake: calc.netStake,
            totalOdds: calc.totalOdds,
            potentialPayout: calc.potentialPayout,
            isWithinLimits: Boolean(calc.isWithinLimits),
            validationError: calc.validationError ?? null,
          });
        } else {
          setServerCalc(null);
        }
      } catch {
        if (!controller.signal.aborted) {
          setServerCalc(null);
        }
      }
    }, 150);

    return () => {
      window.clearTimeout(timer);
      controller.abort();
    };
  }, [isBackendConnected, slipItems, grossStake]);

  const activeServerCalc =
    isBackendConnected && slipItems.length > 0 && grossStake > 0
      ? serverCalc
      : null;

  const netStake = activeServerCalc ? activeServerCalc.netStake : localNetStake;
  const totalOdds = activeServerCalc ? activeServerCalc.totalOdds : localTotalOdds;
  const potentialWin = activeServerCalc
    ? activeServerCalc.potentialPayout
    : localPotentialWin;

  const handleQuickDeposit = async (
    amount: number
  ): Promise<{ ok: boolean; error?: string }> => {
    setFeedback(null);

    if (!isBackendConnected) {
      setWallet((prev) => ({
        ...prev,
        availableBalance: Number((prev.availableBalance + amount).toFixed(2)),
      }));
      setFeedback({
        type: 'success',
        text: `Doładowano saldo dostępne o +${amount.toFixed(2)} PLN (tryb mock).`,
      });
      return { ok: true };
    }

    try {
      const response = await fetch('/api/wallet/deposit', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ amount }),
      });

      const payload = await response.json().catch(() => null);

      if (!response.ok) {
        const errorText =
          payload?.error ??
          `Nie udało się zrealizować depozytu (HTTP ${response.status}).`;
        setFeedback({
          type: 'error',
          text: errorText,
        });
        return { ok: false, error: errorText };
      }

      if (payload && typeof payload.availableBalance === 'number') {
        handleWalletPartialUpdate({
          availableBalance: payload.availableBalance,
          frozenBalance: payload.frozenBalance,
          bonusBalance: payload.bonusBalance,
        });
      }

      setFeedback({
        type: 'success',
        text: `Doładowano saldo dostępne o +${amount.toFixed(2)} PLN.`,
      });
      return { ok: true };
    } catch {
      const errorText = 'Brak połączenia z serwerem BETter.Api podczas depozytu.';
      setFeedback({
        type: 'error',
        text: errorText,
      });
      return { ok: false, error: errorText };
    }
  };

  const handlePlaceBet = async () => {
    setFeedback(null);

    if (slipItems.length === 0) {
      setFeedback({ type: 'error', text: 'Dodaj przynajmniej jedną selekcję do kuponu.' });
      return;
    }
    if (grossStake <= 0) {
      setFeedback({ type: 'error', text: 'Stawka brutto musi być większa od 0 PLN.' });
      return;
    }
    if (grossStake > wallet.availableBalance) {
      setFeedback({
        type: 'error',
        text: 'Niewystarczające środki na Saldzie dostępnym (PU-09 / 5a).',
      });
      return;
    }

    if (!isBackendConnected) {
      const nowIso = new Date().toISOString();
      const newMockSlip: UserBetSlipDto = {
        id: `mock-${Date.now().toString(36)}`,
        type: slipType,
        status: 'Open',
        grossStake,
        netStake: localNetStake,
        totalOdds: localTotalOdds,
        potentialPayout: localPotentialWin,
        createdAt: nowIso,
        items: slipItems.map((item, idx) => ({
          id: `mock-item-${Date.now()}-${idx}`,
          sportEventId: item.sportEventId,
          marketId: item.marketId,
          selectionId: item.selectionId,
          eventName: item.matchName,
          marketName: item.marketName,
          selectionName: item.selectionName,
          lockedOdds: item.odds,
          status: 'Pending',
        })),
      };

      setMockSlips((prev) => [newMockSlip, ...prev]);
      setWallet((prev) => ({
        ...prev,
        availableBalance: Number((prev.availableBalance - grossStake).toFixed(2)),
        frozenBalance: Number((prev.frozenBalance + grossStake).toFixed(2)),
      }));
      setSlipItems([]);
      setFeedback({
        type: 'success',
        text: `Kupon ${slipType} przyjęty (tryb mock). Zamrożono ${grossStake.toFixed(2)} PLN.`,
      });
      return;
    }

    setIsSubmitting(true);

    const requestPayload = {
      stake: grossStake,
      slipType: slipType === 'SOLO' ? 'Solo' : 'Ako',
      items: slipItems.map((item) => ({
        sportEventId: item.sportEventId,
        marketId: item.marketId,
        selectionId: item.selectionId,
        odds: item.odds,
      })),
    };

    try {
      const response = await fetch('/api/slips/place', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(requestPayload),
      });

      const data = await response.json().catch(() => null);

      if (!response.ok) {
        setFeedback({
          type: 'error',
          text:
            data?.error ??
            `Odrzucono kupon przez serwer (HTTP ${response.status}).`,
        });
        return;
      }

      handleWalletPartialUpdate({
        availableBalance: data?.availableBalance,
        frozenBalance: data?.frozenBalance,
        bonusBalance: data?.bonusBalance,
      });

      setSlipItems([]);
      setServerCalc(null);
      setSlipsRefreshTrigger((prev) => prev + 1);
      setFeedback({
        type: 'success',
        text: `Kupon ${slipType} przyjęty (status: ${data?.status ?? 'OPEN'}). Zamrożono ${grossStake.toFixed(2)} PLN.`,
      });
    } catch {
      setFeedback({
        type: 'error',
        text: 'Błąd połączenia z serwerem BETter.Api. Zakład nie został zawarty.',
      });
    } finally {
      setIsSubmitting(false);
    }
  };

  return (
    <div className="min-h-screen bg-abyss text-white flex flex-col selection:bg-royal selection:text-white">
      {/* Górny pasek: Logo + Nawigacja + Status API/SignalR + Symulator + 3 subkonta Portfela */}
      <header className="sticky top-0 z-20 bg-card/95 backdrop-blur-md border-b border-dusk-plum px-4 lg:px-6 py-3 flex flex-wrap items-center justify-between gap-3 shadow-lg shadow-black/60">
        <div className="flex flex-wrap items-center gap-2.5">
          <div className="bg-royal text-white font-black px-3 py-1 rounded-lg text-lg tracking-tight border border-royal-border/80 shadow-md shadow-black/70">
            BETter
          </div>

          {/* Przełącznik widoków: Oferta / Moje Zakłady */}
          <nav className="flex items-center gap-1 bg-surface border border-dusk-plum rounded-lg p-0.5">
            <button
              onClick={() => setActiveView('OFFER')}
              className={`inline-flex items-center gap-1.5 text-xs font-semibold px-2.5 py-1 rounded-md transition cursor-pointer ${
                activeView === 'OFFER'
                  ? 'bg-royal text-white shadow-sm'
                  : 'text-mist hover:text-white'
              }`}
            >
              <LayoutGrid className="w-3.5 h-3.5" />
              Oferta
            </button>

            <button
              onClick={() => setActiveView('MY_BETS')}
              className={`inline-flex items-center gap-1.5 text-xs font-semibold px-2.5 py-1 rounded-md transition cursor-pointer ${
                activeView === 'MY_BETS'
                  ? 'bg-royal text-white shadow-sm'
                  : 'text-mist hover:text-white'
              }`}
            >
              <Receipt className="w-3.5 h-3.5" />
              Moje Zakłady
            </button>
          </nav>

          <span
            className={`inline-flex items-center gap-1.5 text-xs px-2.5 py-0.5 rounded-full border ${
              isBackendConnected
                ? 'bg-royal text-white border-royal-border'
                : 'bg-surface text-mist border-dusk-plum'
            }`}
          >
            {isBackendConnected ? (
              <Wifi className="w-3.5 h-3.5 text-purple-200" />
            ) : (
              <WifiOff className="w-3.5 h-3.5 text-mist" />
            )}
            {isBackendConnected ? 'BETter.Api Online' : 'Mock Oferta'}
          </span>

          {isBackendConnected && (
            <span
              title={`SignalR /hubs/live: ${liveHubStatus}`}
              className={`inline-flex items-center gap-1 text-[11px] px-2 py-0.5 rounded-full border ${
                liveHubStatus === 'connected'
                  ? 'bg-emerald-950/70 text-emerald-300 border-emerald-500/40'
                  : liveHubStatus === 'connecting' || liveHubStatus === 'reconnecting'
                    ? 'bg-amber-950/70 text-amber-300 border-amber-500/40'
                    : 'bg-surface text-mist border-dusk-plum'
              }`}
            >
              <Radio
                className={`w-3 h-3 ${
                  liveHubStatus === 'connected' ? 'animate-pulse text-emerald-400' : ''
                }`}
              />
              {liveHubStatus === 'connected'
                ? 'Live WS'
                : liveHubStatus === 'connecting' || liveHubStatus === 'reconnecting'
                  ? 'WS...'
                  : 'WS Offline'}
            </span>
          )}

          {/* Dyskretny przycisk Panelu Symulatora (Demo) */}
          <button
            onClick={() => setIsDemoModalOpen(true)}
            title="Otwórz panel symulacji Live / VAR / Rozliczeń pod obronę"
            className="inline-flex items-center gap-1 text-[11px] text-mist hover:text-white bg-surface/80 hover:bg-indigo-slate border border-dusk-plum/80 px-2.5 py-1 rounded-lg transition cursor-pointer"
          >
            <FlaskConical className="w-3.5 h-3.5 text-purple-300" />
            <span className="hidden xl:inline">Panel Symulatora (Demo)</span>
            <span className="xl:hidden">Demo</span>
          </button>
        </div>

        {/* 3 subkonta z encji Wallet + przycisk otwarcia modala Portfela */}
        <div className="flex flex-wrap items-center gap-2.5">
          <div className="bg-surface border border-dusk-plum rounded-lg px-3 py-1.5 flex items-center gap-2">
            <button
              onClick={() => setIsWalletModalOpen(true)}
              title="Otwórz pełny widok Portfela (Wypłata / Ledger / Limity)"
              className="flex items-center gap-2 text-left cursor-pointer group"
            >
              <Wallet className="w-4 h-4 text-purple-300 group-hover:text-white transition" />
              <div>
                <div className="text-[10px] uppercase tracking-wider text-mist group-hover:text-purple-200 transition">
                  Saldo dostępne
                </div>
                <div className="text-sm font-bold text-white tabular-nums">
                  {wallet.availableBalance.toFixed(2)} PLN
                </div>
              </div>
            </button>
            <button
              onClick={() => handleQuickDeposit(100)}
              title="Szybki depozyt +100 PLN (POST /api/wallet/deposit)"
              className="ml-0.5 text-mist hover:text-white transition cursor-pointer"
            >
              <PlusCircle className="w-4 h-4" />
            </button>
          </div>

          <button
            onClick={() => setIsWalletModalOpen(true)}
            title="Otwórz Portfel"
            className="bg-surface hover:bg-indigo-slate border border-dusk-plum rounded-lg px-3 py-1.5 flex items-center gap-2 text-left transition cursor-pointer"
          >
            <Lock className="w-4 h-4 text-amber-400" />
            <div>
              <div className="text-[10px] uppercase tracking-wider text-mist">
                Saldo zamrożone (Hold)
              </div>
              <div className="text-sm font-bold text-amber-400 tabular-nums">
                {wallet.frozenBalance.toFixed(2)} PLN
              </div>
            </div>
          </button>

          <button
            onClick={() => setIsWalletModalOpen(true)}
            title="Otwórz Portfel"
            className="bg-surface hover:bg-indigo-slate border border-dusk-plum rounded-lg px-3 py-1.5 flex items-center gap-2 text-left transition cursor-pointer"
          >
            <Gift className="w-4 h-4 text-sky-400" />
            <div>
              <div className="text-[10px] uppercase tracking-wider text-mist">
                Saldo bonusowe
              </div>
              <div className="text-sm font-bold text-sky-300 tabular-nums">
                {wallet.bonusBalance.toFixed(2)} PLN
              </div>
            </div>
          </button>
        </div>
      </header>

      {/* Główna zawartość */}
      {activeView === 'MY_BETS' ? (
        <main className="flex-1 max-w-6xl w-full mx-auto p-4">
          <MyBetsView
            isBackendConnected={isBackendConnected}
            refreshTrigger={slipsRefreshTrigger}
            mockSlips={mockSlips}
            onMockCashout={handleMockCashout}
            onWalletUpdated={handleWalletPartialUpdate}
            onRefreshWallet={refreshWallet}
          />
        </main>
      ) : (
        <main className="flex-1 max-w-7xl w-full mx-auto p-4 grid grid-cols-1 lg:grid-cols-12 gap-4 items-start">
          {/* LEWA KOLUMNA: Ligi */}
          <aside className="lg:col-span-3 bg-card border border-dusk-plum rounded-xl p-3 shadow-lg shadow-black/50">
            <div className="flex items-center gap-2 px-2 py-1.5 mb-2 text-xs font-semibold uppercase tracking-wider text-mist">
              <Trophy className="w-4 h-4 text-purple-300" />
              Rozgrywki / Ligi
            </div>
            <nav className="space-y-1.5">
              {leagues.map((league) => {
                const count =
                  league === 'Wszystkie'
                    ? events.length
                    : events.filter((e) => e.league === league).length;
                const active = selectedLeague === league;

                return (
                  <button
                    key={league}
                    onClick={() => setSelectedLeague(league)}
                    className={`w-full flex items-center justify-between px-3 py-2 rounded-lg text-sm font-medium transition cursor-pointer ${
                      active
                        ? 'bg-royal text-white border border-royal-border shadow-md shadow-black/60 font-semibold'
                        : 'text-mist hover:text-white hover:bg-indigo-slate border border-transparent'
                    }`}
                  >
                    <span className="truncate">{league}</span>
                    <span
                      className={`text-xs px-2 py-0.5 rounded-full ml-2 tabular-nums ${
                        active
                          ? 'bg-abyss text-purple-200 border border-royal-border/50'
                          : 'bg-surface text-mist border border-dusk-plum/60'
                      }`}
                    >
                      {count}
                    </span>
                  </button>
                );
              })}
            </nav>
          </aside>

          {/* ŚRODKOWA KOLUMNA: Lista SportEvents z rynkami i przyciskami kursów */}
          <section className="lg:col-span-6 space-y-3">
            <div className="flex items-center justify-between px-1">
              <h1 className="text-base font-semibold text-white">
                Oferta wydarzeń ({filteredEvents.length})
              </h1>
              <span className="text-xs text-mist">GET /api/events + SignalR</span>
            </div>

            {isLoading ? (
              <div className="bg-card border border-dusk-plum rounded-xl p-8 text-center text-mist text-sm">
                Pobieranie oferty z GET /api/events...
              </div>
            ) : (
              filteredEvents.map((sportEvent) => {
                const primaryMarket = sportEvent.markets[0];
                const activeSlipItem = slipItems.find(
                  (item) => item.sportEventId === sportEvent.id
                );
                const hasScore =
                  typeof sportEvent.homeScore === 'number' &&
                  typeof sportEvent.awayScore === 'number';

                return (
                  <div
                    key={sportEvent.id}
                    className="bg-card border border-dusk-plum rounded-xl p-4 hover:border-royal-border/50 transition shadow-md shadow-black/40"
                  >
                    <div className="flex items-center justify-between text-xs text-mist mb-2">
                      <span className="font-medium text-purple-300/90">
                        {sportEvent.league}
                      </span>
                      <span
                        className={
                          sportEvent.isLive
                            ? 'text-rose-400 font-semibold flex items-center gap-1.5'
                            : 'text-mist'
                        }
                      >
                        {sportEvent.isLive && (
                          <span className="w-2 h-2 rounded-full bg-rose-500 animate-pulse" />
                        )}
                        {sportEvent.startTime}
                      </span>
                    </div>

                    <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-4">
                      <div className="space-y-1 flex-1 min-w-0">
                        <div className="flex items-center justify-between gap-2">
                          <span className="font-semibold text-white truncate">
                            {sportEvent.homeTeam}
                          </span>
                          {hasScore && (
                            <span className="text-sm font-bold text-purple-200 tabular-nums px-1.5">
                              {sportEvent.homeScore}
                            </span>
                          )}
                        </div>
                        <div className="flex items-center justify-between gap-2">
                          <span className="font-semibold text-white truncate">
                            {sportEvent.awayTeam}
                          </span>
                          {hasScore && (
                            <span className="text-sm font-bold text-purple-200 tabular-nums px-1.5">
                              {sportEvent.awayScore}
                            </span>
                          )}
                        </div>
                        {primaryMarket?.isSuspended && (
                          <div className="inline-flex items-center gap-1 text-[11px] text-amber-400 pt-1">
                            <ShieldAlert className="w-3.5 h-3.5" />
                            Rynek zawieszony (Suspended Market / VAR)
                          </div>
                        )}
                      </div>

                      {primaryMarket && (
                        <div className="grid grid-cols-3 gap-2 sm:w-64 shrink-0">
                          {primaryMarket.selections.map((sel) => {
                            const isSelected = activeSlipItem?.selectionId === sel.id;
                            const isCorrelationLocked = Boolean(
                              activeSlipItem && !isSelected
                            );
                            const isMarketLocked = Boolean(
                              primaryMarket.isSuspended || sel.isSuspended
                            );
                            const disabled = isCorrelationLocked || isMarketLocked;
                            const flashDir = oddsFlash[sel.id];

                            const buttonStateClass = isSelected
                              ? 'bg-royal text-white border-royal-border ring-1 ring-royal-border/60 font-bold shadow-lg shadow-black/70 cursor-pointer'
                              : disabled
                                ? 'bg-abyss/80 text-mist/25 border-dusk-plum/30 cursor-not-allowed'
                                : flashDir === 'up'
                                  ? 'bg-emerald-500/25 text-emerald-100 border-emerald-400 ring-1 ring-emerald-400/50 cursor-pointer'
                                  : flashDir === 'down'
                                    ? 'bg-rose-500/25 text-rose-100 border-rose-400 ring-1 ring-rose-400/50 cursor-pointer'
                                    : 'bg-surface text-white border-dusk-plum hover:bg-indigo-slate hover:border-royal-border/70 cursor-pointer';

                            return (
                              <button
                                key={sel.id}
                                disabled={disabled}
                                onClick={() =>
                                  handleToggleSelection(sportEvent, primaryMarket, sel)
                                }
                                title={
                                  isMarketLocked
                                    ? 'Rynek tymczasowo zablokowany'
                                    : isCorrelationLocked
                                      ? 'Blokada korelacji (PU-08): wybrano już typ z tego meczu'
                                      : `${sel.name} @ ${sel.odds.toFixed(2)}`
                                }
                                className={`py-2 px-2.5 rounded-lg border text-center transition-colors duration-300 flex flex-col items-center justify-center ${buttonStateClass}`}
                              >
                                <span
                                  className={`text-[11px] ${
                                    isSelected ? 'text-purple-200 font-semibold' : 'text-mist'
                                  }`}
                                >
                                  {sel.name}
                                </span>
                                <span className="text-sm font-bold tabular-nums flex items-center gap-0.5">
                                  {isMarketLocked ? (
                                    <Lock className="w-3.5 h-3.5 my-0.5 text-mist/40" />
                                  ) : (
                                    <>
                                      {sel.odds.toFixed(2)}
                                      {flashDir === 'up' && (
                                        <span className="text-[10px] text-emerald-300">▲</span>
                                      )}
                                      {flashDir === 'down' && (
                                        <span className="text-[10px] text-rose-300">▼</span>
                                      )}
                                    </>
                                  )}
                                </span>
                              </button>
                            );
                          })}
                        </div>
                      )}
                    </div>
                  </div>
                );
              })
            )}
          </section>

          {/* PRAWA KOLUMNA: Panel kuponu (BetSlip) */}
          <aside className="lg:col-span-3 bg-card border border-dusk-plum rounded-xl p-4 sticky top-20 shadow-lg shadow-black/50">
            <div className="flex items-center justify-between border-b border-dusk-plum pb-3 mb-3">
              <div className="flex items-center gap-2">
                <h2 className="font-semibold text-white">Kupon</h2>
                <span className="bg-royal text-white text-xs font-bold px-2 py-0.5 rounded-full border border-royal-border">
                  {slipItems.length}
                </span>
                {slipItems.length > 0 && (
                  <span className="text-[11px] font-bold px-2 py-0.5 rounded bg-surface text-purple-200 border border-dusk-plum">
                    {slipType}
                  </span>
                )}
              </div>

              {slipItems.length > 0 && (
                <button
                  onClick={() => {
                    setSlipItems([]);
                    setFeedback(null);
                  }}
                  className="text-xs text-mist hover:text-white transition cursor-pointer"
                >
                  Wyczyść
                </button>
              )}
            </div>

            {slipItems.length === 0 ? (
              <div className="py-8 text-center text-xs text-mist border border-dashed border-dusk-plum rounded-lg mb-4 px-3 bg-surface/60">
                Wybierz kurs z oferty, aby utworzyć kupon SOLO lub AKO.
              </div>
            ) : (
              <div className="space-y-2.5 mb-4 max-h-72 overflow-y-auto pr-1">
                {slipItems.map((item) => (
                  <div
                    key={item.sportEventId}
                    className="bg-surface border border-dusk-plum rounded-lg p-2.5 text-xs relative"
                  >
                    <button
                      onClick={() => handleRemoveItem(item.sportEventId)}
                      aria-label="Usuń selekcję"
                      className="absolute top-2.5 right-2.5 text-mist hover:text-white transition cursor-pointer"
                    >
                      <Trash2 className="w-3.5 h-3.5" />
                    </button>
                    <div className="text-white font-medium pr-5 mb-0.5">
                      {item.matchName}
                    </div>
                    <div className="text-[11px] text-mist mb-1">
                      Rynek: {item.marketName}
                    </div>
                    <div className="flex items-center justify-between text-mist">
                      <span>
                        Typ:{' '}
                        <strong className="text-purple-300">{item.selectionName}</strong>
                      </span>
                      <span className="font-bold text-white tabular-nums">
                        {item.odds.toFixed(2)}
                      </span>
                    </div>
                  </div>
                ))}
              </div>
            )}

            {/* Kalkulator kuponu (PU-07: podatek 12%) */}
            <div className="space-y-2.5 border-t border-dusk-plum pt-3 text-sm">
              <div className="flex justify-between text-mist text-xs">
                <span>Kurs całkowity:</span>
                <span className="font-bold text-white tabular-nums">
                  {totalOdds.toFixed(2)}
                </span>
              </div>

              <div>
                <label className="block text-xs text-mist mb-1">
                  Stawka brutto (PLN)
                </label>
                <input
                  type="number"
                  min="2"
                  step="1"
                  value={grossStakeInput}
                  onChange={(e) => setGrossStakeInput(e.target.value)}
                  className="w-full bg-surface border border-dusk-plum rounded-lg px-3 py-2 text-right font-bold text-white focus:outline-none focus:border-royal-border tabular-nums"
                />
              </div>

              <div className="flex justify-between text-mist text-xs">
                <span>Stawka netto (po podatku 12%):</span>
                <span className="font-medium text-white tabular-nums">
                  {netStake.toFixed(2)} PLN
                </span>
              </div>

              <div className="flex justify-between items-center bg-surface border border-dusk-plum rounded-lg px-3 py-2">
                <span className="text-xs text-mist">Przewidywana wygrana:</span>
                <span className="font-bold text-white tabular-nums">
                  {potentialWin.toFixed(2)} PLN
                </span>
              </div>

              {activeServerCalc &&
                !activeServerCalc.isWithinLimits &&
                activeServerCalc.validationError && (
                  <div className="p-2.5 rounded-lg text-xs flex items-start gap-2 border bg-amber-950/70 text-amber-200 border-amber-500/50">
                    <AlertCircle className="w-4 h-4 shrink-0 mt-0.5 text-amber-300" />
                    <span>{activeServerCalc.validationError}</span>
                  </div>
                )}

              {feedback && (
                <div
                  className={`p-2.5 rounded-lg text-xs flex items-start gap-2 border ${
                    feedback.type === 'success'
                      ? 'bg-royal/70 text-white border-royal-border'
                      : 'bg-rose-950/80 text-rose-200 border-rose-500/50'
                  }`}
                >
                  {feedback.type === 'success' ? (
                    <CheckCircle2 className="w-4 h-4 shrink-0 mt-0.5 text-purple-200" />
                  ) : (
                    <AlertCircle className="w-4 h-4 shrink-0 mt-0.5 text-rose-300" />
                  )}
                  <span>{feedback.text}</span>
                </div>
              )}

              <button
                onClick={handlePlaceBet}
                disabled={
                  isSubmitting ||
                  slipItems.length === 0 ||
                  Boolean(activeServerCalc && !activeServerCalc.isWithinLimits)
                }
                className="w-full py-2.5 px-4 rounded-lg font-bold text-sm bg-royal hover:bg-royal-hover disabled:bg-surface disabled:text-mist/30 disabled:border-dusk-plum/40 text-white border border-royal-border transition cursor-pointer disabled:cursor-not-allowed shadow-md shadow-black/60"
              >
                {isSubmitting ? 'Przetwarzanie Hold...' : 'Postaw zakład'}
              </button>
            </div>
          </aside>
        </main>
      )}

      {/* Modal Portfela (Wypłata / Ledger / Limity) */}
      <WalletModal
        isOpen={isWalletModalOpen}
        onClose={() => setIsWalletModalOpen(false)}
        wallet={wallet}
        isBackendConnected={isBackendConnected}
        onWalletUpdated={handleWalletPartialUpdate}
        onQuickDeposit={handleQuickDeposit}
      />

      {/* Modal Symulatora (Demo) */}
      <DemoSimulatorModal
        isOpen={isDemoModalOpen}
        onClose={() => setIsDemoModalOpen(false)}
        events={events}
        isBackendConnected={isBackendConnected}
        onSimulateGoalLocal={handleSimulateGoalLocal}
        onSimulateToggleSuspensionLocal={handleSimulateToggleSuspensionLocal}
        onSimulateFinishLocal={handleSimulateFinishLocal}
      />
    </div>
  );
}

export default App;