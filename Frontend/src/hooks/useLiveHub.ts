import { useEffect, useRef, useState } from 'react';
import * as signalR from '@microsoft/signalr';

export interface OddsUpdatedPayload {
  sportEventId?: string;
  eventId?: string;
  marketId?: string;
  selectionId: string;
  oldOdds?: number;
  newOdds?: number;
  odds?: number;
}

export interface MarketSuspensionChangedPayload {
  sportEventId?: string;
  eventId?: string;
  marketId: string;
  isSuspended: boolean;
}

export interface EventUpdatedPayload {
  sportEventId?: string;
  id?: string;
  status?: string;
  isLive?: boolean;
  homeScore?: number | null;
  awayScore?: number | null;
  startTime?: string;
}

export interface SlipSettledPayload {
  slipId?: string;
  id?: string;
  status?: string;
  settledPayout?: number | null;
  payout?: number | null;
}

interface UseLiveHubOptions {
  enabled: boolean;
  onOddsUpdated: (payload: OddsUpdatedPayload) => void;
  onMarketSuspensionChanged: (payload: MarketSuspensionChangedPayload) => void;
  onEventUpdated: (payload: EventUpdatedPayload) => void;
  onSlipSettled: (payload: SlipSettledPayload) => void;
}

export type LiveHubStatus = 'disconnected' | 'connecting' | 'connected' | 'reconnecting';

export function useLiveHub({
  enabled,
  onOddsUpdated,
  onMarketSuspensionChanged,
  onEventUpdated,
  onSlipSettled,
}: UseLiveHubOptions): LiveHubStatus {
  const [connectionStatus, setConnectionStatus] = useState<LiveHubStatus>('connecting');

  const handlersRef = useRef({
    onOddsUpdated,
    onMarketSuspensionChanged,
    onEventUpdated,
    onSlipSettled,
  });

  useEffect(() => {
    handlersRef.current = {
      onOddsUpdated,
      onMarketSuspensionChanged,
      onEventUpdated,
      onSlipSettled,
    };
  }, [onOddsUpdated, onMarketSuspensionChanged, onEventUpdated, onSlipSettled]);

  useEffect(() => {
    if (!enabled) {
      return;
    }

    let isDisposed = false;

    const connection = new signalR.HubConnectionBuilder()
      .withUrl('/hubs/live')
      .withAutomaticReconnect([0, 2000, 5000, 10000])
      .configureLogging(signalR.LogLevel.Warning)
      .build();

    const connectingTimer = window.setTimeout(() => {
      if (!isDisposed && connection.state === signalR.HubConnectionState.Connecting) {
        setConnectionStatus('connecting');
      }
    }, 0);

    connection.on('OddsUpdated', (payload: OddsUpdatedPayload) => {
      handlersRef.current.onOddsUpdated(payload);
    });

    connection.on('MarketSuspensionChanged', (payload: MarketSuspensionChangedPayload) => {
      handlersRef.current.onMarketSuspensionChanged(payload);
    });

    connection.on('EventUpdated', (payload: EventUpdatedPayload) => {
      handlersRef.current.onEventUpdated(payload);
    });

    connection.on('SlipSettled', (payload: SlipSettledPayload) => {
      handlersRef.current.onSlipSettled(payload);
    });

    connection.onreconnecting(() => {
      if (!isDisposed) setConnectionStatus('reconnecting');
    });

    connection.onreconnected(() => {
      if (!isDisposed) setConnectionStatus('connected');
    });

    connection.onclose(() => {
      if (!isDisposed) setConnectionStatus('disconnected');
    });

    const startPromise = connection
      .start()
      .then(() => {
        if (!isDisposed) setConnectionStatus('connected');
      })
      .catch(() => {
        if (!isDisposed) setConnectionStatus('disconnected');
      });

    return () => {
      isDisposed = true;
      window.clearTimeout(connectingTimer);
      startPromise.finally(() => {
        connection.stop().catch(() => {});
      });
    };
  }, [enabled]);

  return enabled ? connectionStatus : 'disconnected';
}