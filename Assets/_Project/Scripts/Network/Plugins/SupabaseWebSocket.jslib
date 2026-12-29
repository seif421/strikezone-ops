mergeInto(LibraryManager.library, {
    $SzWsState: {
        socket: null,
        queue: [],
        maxQueue: 256
    },

    SzWsConnect__deps: ['$SzWsState'],
    SzWsConnect: function (urlPtr) {
        var url = UTF8ToString(urlPtr);
        if (SzWsState.socket) {
            try {
                SzWsState.socket.onopen = null;
                SzWsState.socket.onmessage = null;
                SzWsState.socket.onerror = null;
                SzWsState.socket.onclose = null;
                SzWsState.socket.close();
            } catch (e) {}
            SzWsState.socket = null;
        }
        SzWsState.queue = [];

        try {
            var ws = new WebSocket(url);
            SzWsState.socket = ws;

            ws.onmessage = function (ev) {
                if (typeof ev.data === 'string') {
                    if (SzWsState.queue.length >= SzWsState.maxQueue) {
                        SzWsState.queue.shift();
                    }
                    SzWsState.queue.push(ev.data);
                }
            };

            ws.onerror = function () {
                // State query handles error/close transitions cleanly
            };

            ws.onclose = function () {
                // Handled via SzWsGetState() === 3
            };
        } catch (err) {
            SzWsState.socket = null;
        }
    },

    SzWsSend__deps: ['$SzWsState'],
    SzWsSend: function (jsonPtr) {
        if (!SzWsState.socket || SzWsState.socket.readyState !== 1) {
            return 0;
        }
        try {
            var payload = UTF8ToString(jsonPtr);
            SzWsState.socket.send(payload);
            return 1;
        } catch (e) {
            return 0;
        }
    },

    SzWsGetState__deps: ['$SzWsState'],
    SzWsGetState: function () {
        if (!SzWsState.socket) {
            return 3;
        }
        return SzWsState.socket.readyState;
    },

    SzWsPollMessage__deps: ['$SzWsState'],
    SzWsPollMessage: function () {
        if (!SzWsState.queue || SzWsState.queue.length === 0) {
            return 0;
        }
        var msg = SzWsState.queue.shift();
        var byteLen = lengthBytesUTF8(msg) + 1;
        var buffer = _malloc(byteLen);
        stringToUTF8(msg, buffer, byteLen);
        return buffer;
    },

    SzWsClose__deps: ['$SzWsState'],
    SzWsClose: function () {
        if (SzWsState.socket) {
            try {
                SzWsState.socket.close();
            } catch (e) {}
            SzWsState.socket = null;
        }
        SzWsState.queue = [];
    },

    SzGetBootParam: function (keyPtr) {
        try {
            var key = UTF8ToString(keyPtr);
            var val = null;
            if (typeof window !== 'undefined') {
                if (window.location && window.location.search) {
                    var params = new URLSearchParams(window.location.search);
                    val = params.get(key);
                }
                if ((!val || val.length === 0) && window.localStorage) {
                    val = window.localStorage.getItem('strikezone_' + key);
                }
            }
            if (!val || val.length === 0) {
                return 0;
            }
            var byteLen = lengthBytesUTF8(val) + 1;
            var buffer = _malloc(byteLen);
            stringToUTF8(val, buffer, byteLen);
            return buffer;
        } catch (e) {
            return 0;
        }
    }
});
