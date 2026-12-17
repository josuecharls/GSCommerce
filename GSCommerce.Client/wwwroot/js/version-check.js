(function () {
    var loaded = document.querySelector('meta[name="gs-version"]');
    var current = loaded ? (loaded.getAttribute("content") || "") : "";
    if (!current || current === "__GSVER__") return;

    fetch("version.json", { cache: "no-store" })
        .then(function (response) { return response.ok ? response.json() : null; })
        .then(function (data) {
            if (!data || !data.version || data.version === "__GSVER__" || data.version === current) return;

            var guard = "gsReloadVersion";
            try {
                if (sessionStorage.getItem(guard) === data.version) return;
                sessionStorage.setItem(guard, data.version);
            } catch (e) { }

            var url = new URL(window.location.href);
            url.searchParams.set("v", data.version);
            window.location.replace(url.toString());
        })
        .catch(function () { });
})();
