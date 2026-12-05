export interface SelectionItem {
  id: string;
  name: string;
  odds: number;
  isSuspended?: boolean;
}

export interface Market {
  id: string;
  name: string;
  isSuspended?: boolean;
  selections: SelectionItem[];
}

export interface SportEvent {
  id: string;
  league: string;
  startTime: string;
  homeTeam: string;
  awayTeam: string;
  status?: string;
  isLive?: boolean;
  homeScore?: number | null;
  awayScore?: number | null;
  markets: Market[];
}

export interface BetSlipItem {
  sportEventId: string;
  marketId: string;
  selectionId: string;
  matchName: string;
  marketName: string;
  selectionName: string;
  odds: number;
}

export type SlipType = 'SOLO' | 'AKO';

export interface WalletState {
  availableBalance: number;
  frozenBalance: number;
  bonusBalance: number;
}

export type NormalizedSlipStatus = 'Open' | 'Won' | 'Lost' | 'Void' | 'CashedOut';
export type NormalizedSelectionStatus = 'Pending' | 'Won' | 'Lost' | 'Void';

export interface UserBetSlipItemDto {
  id: string;
  sportEventId: string;
  marketId: string;
  selectionId: string;
  eventName: string;
  marketName: string;
  selectionName: string;
  lockedOdds: number;
  effectiveOdds?: number;
  status: string | number;
}

export interface UserBetSlipDto {
  id: string;
  type: string | number;
  status: string | number;
  grossStake: number;
  netStake: number;
  totalOdds: number;
  potentialPayout: number;
  settledPayout?: number | null;
  createdAt: string;
  settledAt?: string | null;
  items: UserBetSlipItemDto[];
}

export interface CashoutQuote {
  slipId: string;
  amount: number;
  isAvailable: boolean;
  message?: string | null;
}

export interface LedgerEntryDto {
  id: string;
  betSlipId?: string | null;
  type: string | number;
  amount: number;
  availableBalanceAfter: number;
  frozenBalanceAfter: number;
  bonusBalanceAfter: number;
  description: string;
  createdAt: string;
}

export interface BettingLimitsDto {
  dailyDepositLimit: number | null;
  singleDepositMaxLimit: number | null;
  maxSingleStakeLimit: number | null;
}

export function normalizeSlipStatus(raw: string | number): NormalizedSlipStatus {
  if (typeof raw === 'number') {
    switch (raw) {
      case 1:
        return 'Open';
      case 2:
        return 'Won';
      case 3:
        return 'Lost';
      case 4:
        return 'Void';
      case 5:
        return 'CashedOut';
      default:
        return 'Open';
    }
  }

  const normalized = raw.trim().toLowerCase();
  if (normalized === 'won') return 'Won';
  if (normalized === 'lost') return 'Lost';
  if (normalized === 'void') return 'Void';
  if (normalized === 'cashedout' || normalized === 'cashed_out') return 'CashedOut';
  return 'Open';
}

export function normalizeSelectionStatus(raw: string | number): NormalizedSelectionStatus {
  if (typeof raw === 'number') {
    switch (raw) {
      case 2:
        return 'Won';
      case 3:
        return 'Lost';
      case 4:
        return 'Void';
      default:
        return 'Pending';
    }
  }

  const normalized = raw.trim().toLowerCase();
  if (normalized === 'won') return 'Won';
  if (normalized === 'lost') return 'Lost';
  if (normalized === 'void') return 'Void';
  return 'Pending';
}

export function normalizeSlipType(raw: string | number): SlipType {
  if (raw === 2) return 'AKO';
  if (typeof raw === 'string' && raw.trim().toUpperCase() === 'AKO') return 'AKO';
  return 'SOLO';
}

export function formatTransactionType(raw: string | number): string {
  if (typeof raw === 'number') {
    switch (raw) {
      case 1:
        return 'Depozyt';
      case 2:
        return 'Wypłata';
      case 3:
        return 'Blokada (Hold)';
      case 4:
        return 'Wygrana';
      case 5:
        return 'Zwrot (Void)';
      case 6:
        return 'Cash-out';
      case 7:
        return 'Przegrana';
      default:
        return `Operacja #${raw}`;
    }
  }

  const map: Record<string, string> = {
    deposit: 'Depozyt',
    withdrawal: 'Wypłata',
    hold: 'Blokada (Hold)',
    payout: 'Wygrana',
    refundvoid: 'Zwrot (Void)',
    cashout: 'Cash-out',
    settleloss: 'Przegrana',
  };

  return map[raw.trim().toLowerCase()] ?? raw;
}