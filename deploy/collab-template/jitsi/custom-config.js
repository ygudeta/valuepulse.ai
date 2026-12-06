// ValuePulse: no Jitsi logo or deep links inside CollabIQ calls.
config.defaultLogoUrl = '';
config.hideLogo = true;
config.disableDeepLinking = true;

// ValuePulse: PulseIQ meeting notes without a screen-share prompt. CollabIQ (the page embedding this call) asks
// over postMessage; this page already plays everyone's audio and has the microphone, so it mixes them and records
// audio only, then hands the recording back. Only the CollabIQ origins below may ask.
(function () {
    var ALLOWED = ['__APP_ORIGIN__'];
    var rec = null, chunks = [], ctx = null, dest = null, mic = null, timer = null, linked = {};
    function link() {
        document.querySelectorAll('audio').forEach(function (a) {
            // by track: with two people Jitsi moves from the bridge to a direct (P2P) connection and the stream id stays
            var s = a.srcObject;
            if (!s || !s.getAudioTracks) return;
            s.getAudioTracks().forEach(function (t) {
                if (linked[t.id] || t.readyState !== 'live') return;
                try { ctx.createMediaStreamSource(new MediaStream([t])).connect(dest); linked[t.id] = true; } catch (e) { /* not a live track */ }
            });
        });
    }
    window.addEventListener('message', function (ev) {
        var d = ev.data;
        if (!d || d.collabiq !== 'notes' || ALLOWED.indexOf(ev.origin) < 0) return;
        var reply = function (m) { ev.source.postMessage(Object.assign({ collabiq: 'notes' }, m), ev.origin); };
        if (d.cmd === 'start' && !rec) {
            ctx = new AudioContext();
            dest = ctx.createMediaStreamDestination();
            linked = {};
            navigator.mediaDevices.getUserMedia({ audio: { echoCancellation: true, noiseSuppression: true } })
                .then(function (s) { mic = s; ctx.createMediaStreamSource(s).connect(dest); })
                .catch(function () { /* notes still get the others */ })
                .then(function () {
                    link();
                    timer = setInterval(link, 2000); // people who join later
                    var type = MediaRecorder.isTypeSupported('audio/webm;codecs=opus') ? 'audio/webm;codecs=opus' : 'audio/webm';
                    rec = new MediaRecorder(dest.stream, { mimeType: type, audioBitsPerSecond: 32000 });
                    chunks = [];
                    rec.ondataavailable = function (e) { if (e.data.size) chunks.push(e.data); };
                    rec.start(4000);
                    reply({ state: 'started' });
                });
        }
        if (d.cmd === 'stop') {
            if (!rec) return reply({ state: 'stopped', blob: null });
            rec.onstop = function () {
                clearInterval(timer);
                if (mic) mic.getTracks().forEach(function (t) { t.stop(); });
                ctx.close();
                reply({ state: 'stopped', blob: new Blob(chunks, { type: 'audio/webm' }) });
                rec = null; mic = null;
            };
            rec.stop();
        }
        if (d.cmd === 'ping') reply({ state: rec ? 'recording' : 'ready' });
    });
})();
