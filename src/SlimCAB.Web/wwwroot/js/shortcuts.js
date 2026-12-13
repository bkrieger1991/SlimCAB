window.slimCab = {
    getPref: function (key) {
        try {
            return window.localStorage.getItem(key);
        } catch {
            return null;
        }
    },

    setPref: function (key, value) {
        try {
            window.localStorage.setItem(key, value);
        } catch {
            // Ignore storage errors in restricted contexts.
        }
    },

    copyText: async function (text) {
        if (navigator.clipboard && navigator.clipboard.writeText) {
            await navigator.clipboard.writeText(text);
            return true;
        }
        return false;
    },

    registerShortcuts: function (dotNetRef) {
        if (window._slimCabKeyHandler) {
            document.removeEventListener('keydown', window._slimCabKeyHandler);
        }

        window._slimCabKeyHandler = function (e) {
            const tag = (e.target && e.target.tagName) ? e.target.tagName.toUpperCase() : '';
            const isEditable = tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || (e.target && e.target.isContentEditable);
            if (isEditable || e.ctrlKey || e.metaKey || e.altKey) {
                return;
            }

            const key = e.key;
            if (key === 'n' || key === 'N' || key === '/') {
                e.preventDefault();
                dotNetRef.invokeMethodAsync('OnGlobalKeyPressed', key);
            }
        };

        document.addEventListener('keydown', window._slimCabKeyHandler);
    },

    registerMeetingShortcuts: function (dotNetRef) {
        if (window._slimCabMeetingKeyHandler) {
            document.removeEventListener('keydown', window._slimCabMeetingKeyHandler);
        }

        window._slimCabMeetingKeyHandler = function (e) {
            const tag = (e.target && e.target.tagName) ? e.target.tagName.toUpperCase() : '';
            const isEditable = tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || (e.target && e.target.isContentEditable);
            if (isEditable || e.ctrlKey || e.metaKey || e.altKey) {
                return;
            }

            const supported = ['ArrowRight', 'ArrowLeft', 'j', 'J', 'k', 'K', 'a', 'A', 'c', 'C', 'd', 'D', 'f', 'F', ' '];
            if (supported.includes(e.key)) {
                e.preventDefault();
                dotNetRef.invokeMethodAsync('OnMeetingKeyPressed', e.key);
            }
        };

        document.addEventListener('keydown', window._slimCabMeetingKeyHandler);
    },

    unregisterMeetingShortcuts: function () {
        if (window._slimCabMeetingKeyHandler) {
            document.removeEventListener('keydown', window._slimCabMeetingKeyHandler);
            window._slimCabMeetingKeyHandler = null;
        }
    }
};
