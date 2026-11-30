import { apiFetch, type ApiFetchInit, type ApiResponse } from '@/lib/api-fetch';
import { JINGLE_ACCEPT, JINGLE_SETTING_KEY, type JingleStatus } from '@/lib/idle-jingle';

/** One media row as the integrity checker sees it (GET /system/media-integrity). */
export interface MediaIntegrityItem {
    mediaId: number;
    mediaUuid: string;
    displayName?: string | null;
    storedName?: string | null;
    status: 'ok' | 'unknown' | 'mismatch' | 'missing' | 'loop-suspect' | string;
    note?: string | null;
    checkedUtc?: string | null;
    downloadsLastHour: number;
}

export interface MediaIntegrityReport {
    lastRunUtc?: string | null;
    lastRunSummary?: string | null;
    quarantined: number;
    items: MediaIntegrityItem[];
}

export const systemApi = {
    /** `init` lets the web player pass `{ scope: 'device', deviceToken }` (round-4 #9). */
    getSetting: async (key: string, init?: ApiFetchInit) => {
        return apiFetch(`/system/settings/${key}`, init);
    },
    /**
     * The idle jingle id for a player that can show an image OR a video (BUG-JINGLE-02). API 2.8.16+
     * answers "" when the configured media is missing, quarantined or not showable; an older API ignores
     * the query and answers the raw setting.
     */
    getIdleJingle: async (init?: ApiFetchInit): Promise<ApiResponse<string>> => {
        return apiFetch(`/system/settings/${JINGLE_SETTING_KEY}?accept=${encodeURIComponent(JINGLE_ACCEPT)}`, init);
    },
    /** Admin: what the jingle is and how many online screens cannot show a video (API 2.8.16+). */
    idleJingleStatus: async (): Promise<ApiResponse<JingleStatus>> => {
        return apiFetch('/system/settings/safety-jingle/status');
    },
    setSetting: async (key: string, value: string) => {
        return apiFetch('/system/settings', {
            method: 'POST',
            body: JSON.stringify({ key, value })
        });
    },
    syncMedia: async () => {
        return apiFetch('/server/sync-media', {
            method: 'POST'
        });
    },

    /** Media integrity (API 2.8.15): files held back from the screens; `all` lists every row. */
    mediaIntegrity: async (all = false): Promise<ApiResponse<MediaIntegrityReport>> => {
        return apiFetch(`/system/media-integrity${all ? '?all=true' : ''}`);
    },
    mediaIntegrityRun: async (): Promise<ApiResponse<{ ok: number; quarantined: number }>> => {
        return apiFetch('/system/media-integrity/run', { method: 'POST' });
    },
    mediaIntegrityAcceptDisk: async (mediaId: string): Promise<ApiResponse<null>> => {
        return apiFetch(`/system/media-integrity/${encodeURIComponent(mediaId)}/accept-disk`, { method: 'POST' });
    },
};
