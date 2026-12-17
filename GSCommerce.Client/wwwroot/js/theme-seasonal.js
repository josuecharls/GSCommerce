(function () {
    // Campañas. El sistema arranca siempre con los colores originales.
    // El tema de temporada solo se aplica si el usuario lo elige.
    // 10-26 dic: Navidad
    // 27 dic - 1 ene: Año Nuevo
    // 20-29 jul: Independencia del Perú
    // Vista previa opcional: ?tema=navidad | anio-nuevo | fiestas-patrias | default | auto
    var TEMAS = { navidad: 1, "anio-nuevo": 1, "fiestas-patrias": 1, "default": 1 };
    var KEY = "gsTemaTemporada";
    var PREVIEW = "gsTemaPreview";

    function resolverTema(fecha) {
        var mes = fecha.getMonth() + 1;
        var dia = fecha.getDate();

        if (mes === 12 && dia >= 10 && dia <= 26) return "navidad";
        if ((mes === 12 && dia >= 27) || (mes === 1 && dia === 1)) return "anio-nuevo";
        if (mes === 7 && dia >= 20 && dia <= 29) return "fiestas-patrias";
        return "default";
    }

    function temaDesdeUrl() {
        try {
            var params = new URLSearchParams(window.location.search);
            return (params.get("tema") || "").toLowerCase();
        } catch (e) {
            return "";
        }
    }

    function leer(storage, key) {
        try { return storage.getItem(key) || ""; } catch (e) { return ""; }
    }

    function guardar(storage, key, value) {
        try { storage.setItem(key, value); } catch (e) { }
    }

    function borrar(storage, key) {
        try { storage.removeItem(key); } catch (e) { }
    }

    function temporadaDelDia() {
        return resolverTema(new Date());
    }

    function previewActivo() {
        var pedido = temaDesdeUrl();
        if (pedido === "auto") {
            borrar(sessionStorage, PREVIEW);
            return "";
        }
        if (TEMAS[pedido]) {
            guardar(sessionStorage, PREVIEW, pedido);
            return pedido;
        }
        // Sin ?tema= la vista previa no se conserva: el sistema vuelve a los colores originales
        // salvo que el usuario haya elegido el tema de temporada.
        borrar(sessionStorage, PREVIEW);
        return "";
    }

    function temaElegido() {
        var temporada = temporadaDelDia();
        if (temporada === "default") return "default";
        return leer(localStorage, KEY) === temporada ? temporada : "default";
    }

    function aplicar() {
        var preview = previewActivo();
        var tema = TEMAS[preview] ? preview : temaElegido();
        document.documentElement.setAttribute("data-theme", tema);
        window.__GS_THEME = tema;
        return tema;
    }

    window.gsTheme = {
        temporadaDisponible: function () {
            return temporadaDelDia() !== "default";
        },
        temaTemporada: function () {
            return temporadaDelDia();
        },
        temaActual: function () {
            return document.documentElement.getAttribute("data-theme") || "default";
        },
        activarTemporada: function () {
            var temporada = temporadaDelDia();
            if (temporada === "default") return aplicar();
            borrar(sessionStorage, PREVIEW);
            guardar(localStorage, KEY, temporada);
            return aplicar();
        },
        usarOriginal: function () {
            borrar(sessionStorage, PREVIEW);
            borrar(localStorage, KEY);
            return aplicar();
        },
        alternar: function () {
            return this.temaActual() === "default" ? this.activarTemporada() : this.usarOriginal();
        }
    };

    aplicar();
})();
