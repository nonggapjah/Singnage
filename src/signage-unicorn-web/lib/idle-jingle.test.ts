import { describe, it, expect } from 'vitest';
import { jingleKindOf, jingleSelectionNotice, describeJingleStatus, type JingleStatus } from './idle-jingle';

// BUG-JINGLE-02 (web 2.4.23): the console tells the admin what each screen will show before a jingle is set.
describe('jingleKindOf', () => {
    it('decides from the first name with a recognisable extension', () => {
        expect(jingleKindOf('VDO Visual Villa.mp4')).toBe('video');
        expect(jingleKindOf('Visual Villa', '/media/183feb57_v2.mp4?x=1')).toBe('video');
        expect(jingleKindOf('poster.PNG')).toBe('image');
        expect(jingleKindOf('spot.mp3')).toBe('audio');
        expect(jingleKindOf(null, undefined, '')).toBe('unknown');
        expect(jingleKindOf('/media/file')).toBe('unknown');
    });
});

describe('jingleSelectionNotice', () => {
    it('allows images without caveat', () => {
        expect(jingleSelectionNotice('image', 120)).toMatchObject({ allowed: true, tone: 'ok' });
    });
    it('warns about a video while legacy screens are online, and says how many', () => {
        const n = jingleSelectionNotice('video', 37);
        expect(n.allowed).toBe(true);
        expect(n.tone).toBe('warn');
        expect(n.text).toContain('37 online screens');
        expect(n.text).toContain('2.8.9');
        expect(jingleSelectionNotice('video', 1).text).toContain('1 online screen still runs');
    });
    it('accepts a video cleanly once no legacy screen is online, and warns generically when the count is unknown', () => {
        expect(jingleSelectionNotice('video', 0)).toMatchObject({ allowed: true, tone: 'ok' });
        expect(jingleSelectionNotice('video', null)).toMatchObject({ allowed: true, tone: 'warn' });
    });
    it('blocks audio and unknown files', () => {
        expect(jingleSelectionNotice('audio', 0)).toMatchObject({ allowed: false, tone: 'block' });
        expect(jingleSelectionNotice('unknown', 0)).toMatchObject({ allowed: false, tone: 'block' });
    });
});

describe('describeJingleStatus', () => {
    const base: JingleStatus = {
        mediaId: '14', displayName: 'VDO Visual Villa', fileName: 'VDO Visual Villa.mp4', kind: 'video', status: 'ok',
        screensOnline: 280, legacyScreensOnline: 275, legacyScreensTotal: 340, firstVideoCapableClient: '2.8.9', legacyScreensGetBundledPicture: true,
    };
    it('names the 27-11-2026 situation: a video jingle while most screens cannot show it', () => {
        const d = describeJingleStatus(base);
        expect(d.tone).toBe('warn');
        expect(d.text).toContain('275 of 280');
        expect(d.text).toContain('built-in picture');
    });
    it('is calm when every screen can show it, and blunt when the media is gone', () => {
        expect(describeJingleStatus({ ...base, legacyScreensOnline: 0 }).tone).toBe('ok');
        expect(describeJingleStatus({ ...base, kind: 'image' }).tone).toBe('ok');
        expect(describeJingleStatus({ ...base, status: 'missing' })).toMatchObject({ tone: 'block' });
        expect(describeJingleStatus({ ...base, status: 'quarantined' }).text).toContain('integrity');
        expect(describeJingleStatus({ ...base, status: 'unset', mediaId: null }).tone).toBe('muted');
        expect(describeJingleStatus(null).tone).toBe('muted');
    });
});
