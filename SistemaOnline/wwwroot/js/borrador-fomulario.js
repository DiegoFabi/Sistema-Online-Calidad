/* =====================================================================
   Borrador automático de formularios (persistencia del pedido en curso).
   Guarda en el navegador lo que se va llenando y lo recupera si la persona
   sale de la página por error (p. ej. cambia de menú) y luego regresa.
   Uso: <form data-borrador="clave-unica" ...>
        El borrador se descarta al enviar el formulario o con el botón "Descartar".
   ===================================================================== */
(function () {
    'use strict';
    var VIGENCIA_MS = 12 * 60 * 60 * 1000; // 12 horas

    function leer(clave) {
        try {
            var datos = JSON.parse(localStorage.getItem(clave) || 'null');
            if (!datos || Date.now() - datos.ts > VIGENCIA_MS) { localStorage.removeItem(clave); return null; }
            return datos;
        } catch (e) { return null; }
    }

    function campos(form) {
        // form.elements incluye también los campos asociados con el atributo form="..."
        return Array.prototype.filter.call(form.elements, function (el) {
            return el.name && !el.disabled && el.type !== 'hidden' && el.type !== 'submit' && el.type !== 'button' && el.type !== 'file'
                && el.name !== '__RequestVerificationToken';
        });
    }

    function capturar(form) {
        var valores = {};
        var hayDatos = false;
        campos(form).forEach(function (el) {
            if (el.type === 'checkbox' || el.type === 'radio') {
                if (!valores[el.name]) valores[el.name] = [];
                if (el.checked) { valores[el.name].push(el.value); hayDatos = true; }
            } else {
                valores[el.name] = el.value;
            }
        });
        return hayDatos ? valores : null;
    }

    function restaurar(form, valores, conservar) {
        var lista = campos(form);
        // 1) campos simples (menos los que deben conservarse, p. ej. la mesa elegida en el mapa)
        lista.forEach(function (el) {
            if (el.type === 'checkbox' || el.type === 'radio' || !(el.name in valores)) return;
            if (conservar.indexOf(el.name) >= 0 && el.value) return;
            if (el.type === 'number' && /^CantidadesProductos/.test(el.name)) return;
            el.value = valores[el.name];
        });
        // 2) casillas: se dispara "change" para que la página muestre lo que dependa de ellas
        lista.forEach(function (el) {
            if (el.type !== 'checkbox' && el.type !== 'radio') return;
            var marcado = (valores[el.name] || []).indexOf(el.value) >= 0;
            if (el.checked !== marcado) {
                el.checked = marcado;
                el.dispatchEvent(new Event('change', { bubbles: true }));
            }
        });
        // 3) cantidades (después de las casillas, que las reinician)
        lista.forEach(function (el) {
            if (el.type === 'number' && el.name in valores) el.value = valores[el.name];
        });
        form.dispatchEvent(new Event('input', { bubbles: true }));
    }

    function aviso(form, clave) {
        var caja = document.createElement('div');
        caja.setAttribute('role', 'status');
        caja.className = 'flex items-center justify-between gap-sm p-md rounded-lg bg-tertiary-container text-on-tertiary-container text-body-md';
        caja.innerHTML = '<span class="flex items-center gap-xs"><span class="material-symbols-outlined text-[18px]" aria-hidden="true">history</span>' +
            'Se recuperó el pedido que estabas registrando.</span>' +
            '<button type="button" class="font-bold underline">Descartar</button>';
        caja.querySelector('button').addEventListener('click', function () {
            localStorage.removeItem(clave);
            window.location.reload();
        });
        form.insertBefore(caja, form.firstChild);
    }

    document.addEventListener('DOMContentLoaded', function () {
        document.querySelectorAll('form[data-borrador]').forEach(function (form) {
            var clave = 'rs-borrador-' + form.getAttribute('data-borrador');
            var conservar = (form.getAttribute('data-borrador-conservar') || '').split(',').filter(Boolean);
            // Si el servidor devolvió el formulario con errores, sus datos ya vienen cargados.
            var conErrores = form.getAttribute('data-borrador-errores') === 'true';
            var previo = leer(clave);
            if (previo && !conErrores) {
                restaurar(form, previo.valores, conservar);
                aviso(form, clave);
            }

            var temporizador;
            function guardar() {
                clearTimeout(temporizador);
                temporizador = setTimeout(function () {
                    try {
                        var valores = capturar(form);
                        if (valores) localStorage.setItem(clave, JSON.stringify({ ts: Date.now(), valores: valores }));
                        else localStorage.removeItem(clave);
                    } catch (e) { /* almacenamiento no disponible: se sigue sin borrador */ }
                }, 300);
            }
            form.addEventListener('input', guardar);
            form.addEventListener('change', guardar);
            // también los campos que están fuera del <form> pero asociados con form="..."
            document.querySelectorAll('[form="' + form.id + '"]').forEach(function (el) {
                el.addEventListener('input', guardar);
                el.addEventListener('change', guardar);
            });
            form.addEventListener('submit', function () {
                clearTimeout(temporizador);
                try { localStorage.removeItem(clave); } catch (e) { /* sin almacenamiento */ }
            });
        });
    });
})();