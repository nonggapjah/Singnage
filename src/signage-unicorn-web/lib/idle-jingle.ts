// Idle "safety jingle" rules shared by the admin media page and the web player (web 2.4.23, BUG-JINGLE-02).
//
// 27-11-2026: the admin chose a video as the jingle; every kiosk up to client 2.8.9 shows the jingle in an
// <img>, so idle screens painted a black panel with the alt text "Safety Jingle". The API (2.8.16) now
// withholds a video from callers that cannot show one; the console explains the consequence before the
// admin confirms, and refuses what no screen can show at all.

export type JingleKind = 'image' | 'video' | 'audio' | 'unknown';

export const JINGLE_SETTING_KEY = 'safety_jingle_id';
/** What the web player can show (it renders a <video> for a video jingle since 2.4.23). */
export const JINGLE_ACCEPT = 'image,video';
/** First kiosk client that shows a video jingle (client 2.8.9, BUG-JINGLE-01). */
export const FIRST_VIDEO_CAPABLE_CLIENT = '2.8.9';

const VIDEO_EXT = /\.(mp4|m4v|webm|mov|mkv|avi)$/i;
const IMAGE_EXT = /\.(png|jpe?g|gif|webp|bmp)$/i;
const AUDIO_EXT = /\.(mp3|wav|m4a|aac|ogg)$/i;

/** Kind from the first name with a recognisable extension (display name, file name, blob url); query strings ignored. */
export function jingleKindOf(...names: Array<string | null | undefined>): JingleKind {
    for (const raw of names) {
        if (!raw) continue;
        const n = String(raw).split(/[?#]/)[0];
        if (VIDEO_EXT.test(n)) return 'video';
        if (IMAGE_EXT.test(n)) return 'image';
        if (AUDIO_EXT.test(n)) return 'audio';
    }
    return 'unknown';
}

export interface JingleStatus {
    mediaId?: string | null;
    displayName?: string | null;
    fileName?: string | null;
    kind?: JingleKind | null;
    status: string; // ok | unset | missing | inactive | expired | quarantined | unsupported
    screensOnline: number;
    legacyScreensOnline: number;
    legacyScreensTotal: number;
    firstVideoCapableClient: string;
    legacyScreensGetBundledPicture: boolean;
}

export interface JingleSelectionNotice {
    /** false = the button is disabled; the API would refuse it too. */
    allowed: boolean;
    tone: 'ok' | 'warn' | 'block';
    text: string;
}

/**
 * What to tell the admin about making this media the jingle.
 * `legacyScreensOnline` = online screens below 2.8.9 (null when the status call failed).
 */
export function jingleSelectionNotice(kind: JingleKind, legacyScreensOnline: number | null | undefined): JingleSelectionNotice {
    if (kind === 'image') {
        return { allowed: true, tone: 'ok', text: 'An image: every screen shows it while idle.' };
    }
    if (kind === 'video') {
        if (legacyScreensOnline == null) {
            return {
                allowed: true, tone: 'warn',
                text: `A video: screens on client ${FIRST_VIDEO_CAPABLE_CLIENT} or newer loop it muted while idle; older screens keep their built-in picture instead (the server never sends them a video).`,
            };
        }
        if (legacyScreensOnline === 0) {
            return { allowed: true, tone: 'ok', text: 'A video: every online screen can show it (muted, looping) while idle.' };
        }
        return {
            allowed: true, tone: 'warn',
            text: `A video: ${legacyScreensOnline} online screen${legacyScreensOnline === 1 ? '' : 's'} still run${legacyScreensOnline === 1 ? 's' : ''} a client below ${FIRST_VIDEO_CAPABLE_CLIENT} and will show the built-in picture instead until updated. Pick an image if every screen must show this.`,
        };
    }
    if (kind === 'audio') {
        return { allowed: false, tone: 'block', text: 'An audio file cannot be shown on an idle screen. The jingle must be an image or a video.' };
    }
    return { allowed: false, tone: 'block', text: 'Unrecognised file type. The jingle must be an image or a video.' };
}

/** One line for the current jingle, for the media page header. */
export function describeJingleStatus(s: JingleStatus | null | undefined): { tone: 'ok' | 'warn' | 'block' | 'muted'; text: string } {
    if (!s) return { tone: 'muted', text: 'Idle picture: status unavailable.' };
    const name = s.displayName || s.fileName || (s.mediaId ? `media ${s.mediaId}` : '');
    switch (s.status) {
        case 'unset':
            return { tone: 'muted', text: 'Idle picture: none configured; screens show their built-in picture.' };
        case 'ok':
            if (s.kind === 'video' && s.legacyScreensOnline > 0) {
                return { tone: 'warn', text: `Idle picture: "${name}" (video). ${s.legacyScreensOnline} of ${s.screensOnline} online screens run a client below ${s.firstVideoCapableClient} and show the built-in picture instead.` };
            }
            return { tone: 'ok', text: `Idle picture: "${name}" (${s.kind}); every online screen can show it.` };
        case 'missing':
            return { tone: 'block', text: `Idle picture: media ${s.mediaId} no longer exists; screens show their built-in picture. Pick a new one.` };
        case 'inactive':
            return { tone: 'block', text: `Idle picture: "${name}" is deleted or inactive; screens show their built-in picture. Pick a new one.` };
        case 'expired':
            return { tone: 'block', text: `Idle picture: "${name}" has expired; screens show their built-in picture. Pick a new one.` };
        case 'quarantined':
            return { tone: 'block', text: `Idle picture: "${name}" is held back by the integrity checker; screens show their built-in picture until it is fixed.` };
        case 'unsupported':
            return { tone: 'block', text: `Idle picture: "${name}" is not an image or a video; screens show their built-in picture. Pick a new one.` };
        default:
            return { tone: 'muted', text: `Idle picture: ${s.status}.` };
    }
}
