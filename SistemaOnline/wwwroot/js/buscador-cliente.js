/* =====================================================================
   Buscador de clientes (nombre, apellido o DNI) para los formularios.
   - Coincidencias de la base de datos mientras se escribe.
   - Si se escribe un DNI que no está registrado, muestra el nombre (RENIEC)
     y un botón "Agregar cliente" que lo registra y lo deja seleccionado.
   Marcado: _BuscadorCliente.cshtml (atributo data-buscador-cliente).
   ===================================================================== */
(function () {
    'use strict';

    function token() {
        var t = document.querySelector('input[name="__RequestVerificationToken"]');
        return t ? t.value : '';
    }

    function iniciar(raiz) {
        if (raiz.dataset.listo) return;
        raiz.dataset.listo = '1';
        var valor = raiz.querySelector('.bc-valor');
        var input = raiz.querySelector('.bc-input');
        var lista = raiz.querySelector('.bc-lista');
        var estado = raiz.querySelector('.bc-estado');
        var busqueda = raiz.querySelector('.bc-busqueda');
        var elegido = raiz.querySelector('.bc-elegido');
        var elegidoTexto = raiz.querySelector('.bc-elegido-texto');
        var temporizador, activo = -1, opciones = [];

        function cerrar() { lista.classList.add('hidden'); input.setAttribute('aria-expanded', 'false'); activo = -1; }

        function seleccionar(id, texto) {
            valor.value = id;
            elegidoTexto.textContent = texto;
            elegido.classList.remove('hidden');
            busqueda.classList.add('hidden');
            cerrar();
            valor.dispatchEvent(new Event('change', { bubbles: true }));
            elegido.querySelector('.bc-quitar').focus();
        }

        raiz.querySelector('.bc-quitar').addEventListener('click', function () {
            valor.value = '';
            elegido.classList.add('hidden');
            busqueda.classList.remove('hidden');
            input.value = '';
            input.focus();
            valor.dispatchEvent(new Event('change', { bubbles: true }));
        });

        function marcar(i) {
            opciones.forEach(function (o, k) {
                o.classList.toggle('bg-surface-container-high', k === i);
                o.setAttribute('aria-selected', k === i ? 'true' : 'false');
            });
            activo = i;
            if (opciones[i]) { input.setAttribute('aria-activedescendant', opciones[i].id); opciones[i].scrollIntoView({ block: 'nearest' }); }
        }

        function opcion(id, html, accion) {
            var li = document.createElement('li');
            li.id = raiz.querySelector('.bc-lista').id + '-' + opciones.length;
            li.setAttribute('role', 'option');
            li.className = 'px-md py-sm cursor-pointer hover:bg-surface-container-high text-body-md';
            li.innerHTML = html;
            li.addEventListener('mousedown', function (e) { e.preventDefault(); accion(); });
            li._accion = accion;
            lista.appendChild(li);
            opciones.push(li);
        }

        function texto(s) { var d = document.createElement('div'); d.textContent = s == null ? '' : s; return d.innerHTML; }

        function agregar(dni, nombre) {
            var datos = new URLSearchParams();
            datos.append('dni', dni);
            datos.append('nombre', nombre);
            datos.append('__RequestVerificationToken', token());
            estado.textContent = 'Registrando cliente...';
            fetch(raiz.dataset.urlAgregar, { method: 'POST', body: datos, headers: { 'Content-Type': 'application/x-www-form-urlencoded' } })
                .then(function (r) { return r.json().then(function (j) { return { ok: r.ok, j: j }; }); })
                .then(function (res) {
                    if (!res.ok) { estado.textContent = res.j.mensaje || 'No se pudo registrar el cliente.'; return; }
                    estado.textContent = 'Cliente registrado y seleccionado.';
                    seleccionar(res.j.id, res.j.texto);
                })
                .catch(function () { estado.textContent = 'No se pudo registrar el cliente.'; });
        }

        function mostrar(datos) {
            lista.innerHTML = ''; opciones = []; activo = -1;
            (datos.resultados || []).forEach(function (c) {
                var doc = c.dni ? 'DNI ' + c.dni : (c.ruc ? 'RUC ' + c.ruc : 'sin documento');
                opcion(c.id, '<span class="font-bold">' + texto(c.texto) + '</span> <span class="text-label-md text-on-surface-variant">· ' + texto(doc) + '</span>',
                    function () { seleccionar(c.id, c.texto); });
            });
            if (datos.nuevo) {
                if (datos.nuevo.nombre) {
                    opcion(null, '<span class="flex items-center justify-between gap-sm"><span>' + texto(datos.nuevo.nombre) +
                        ' <span class="text-label-md text-on-surface-variant">· DNI ' + texto(datos.nuevo.dni) + ' (no registrado)</span></span>' +
                        '<span class="inline-flex items-center gap-xs h-8 px-sm rounded-lg bg-primary text-on-primary font-label-md text-label-md whitespace-nowrap">' +
                        '<span class="material-symbols-outlined text-[16px]" aria-hidden="true">person_add</span>Agregar cliente</span></span>',
                        function () { agregar(datos.nuevo.dni, datos.nuevo.nombre); });
                } else {
                    opcion(null, '<span class="flex items-center justify-between gap-sm"><span>DNI ' + texto(datos.nuevo.dni) +
                        ' no registrado. <span class="text-label-md text-on-surface-variant">' + texto(datos.mensaje || '') + '</span></span>' +
                        '<span class="inline-flex items-center gap-xs h-8 px-sm rounded-lg bg-primary text-on-primary font-label-md text-label-md whitespace-nowrap">' +
                        '<span class="material-symbols-outlined text-[16px]" aria-hidden="true">person_add</span>Agregar cliente</span></span>',
                        function () {
                            var nombre = window.prompt('Nombre completo del cliente con DNI ' + datos.nuevo.dni + ':');
                            if (nombre && nombre.trim().length >= 3) agregar(datos.nuevo.dni, nombre.trim());
                        });
                }
            }
            if (!opciones.length) {
                estado.textContent = /^\d+$/.test(input.value.trim())
                    ? 'Sin coincidencias. Si es un DNI, escribe los 8 dígitos para buscarlo y agregarlo.'
                    : 'Sin coincidencias. Escribe el DNI para registrar a un cliente nuevo.';
                cerrar();
                return;
            }
            estado.textContent = opciones.length + ' resultado(s). Usa las flechas y Enter para elegir.';
            lista.classList.remove('hidden');
            input.setAttribute('aria-expanded', 'true');
        }

        input.addEventListener('input', function () {
            clearTimeout(temporizador);
            var q = input.value.trim();
            if (q.length < 2) { cerrar(); estado.textContent = 'Escribe al menos 2 letras o un DNI de 8 dígitos.'; return; }
            estado.textContent = 'Buscando...';
            temporizador = setTimeout(function () {
                fetch(raiz.dataset.urlBuscar + '?q=' + encodeURIComponent(q))
                    .then(function (r) { return r.json(); })
                    .then(mostrar)
                    .catch(function () { estado.textContent = 'No se pudo buscar. Inténtalo de nuevo.'; });
            }, 250);
        });
        input.addEventListener('keydown', function (e) {
            if (lista.classList.contains('hidden')) return;
            if (e.key === 'ArrowDown') { e.preventDefault(); marcar(Math.min(activo + 1, opciones.length - 1)); }
            else if (e.key === 'ArrowUp') { e.preventDefault(); marcar(Math.max(activo - 1, 0)); }
            else if (e.key === 'Enter') { if (activo >= 0) { e.preventDefault(); opciones[activo]._accion(); } }
            else if (e.key === 'Escape') { cerrar(); }
        });
        input.addEventListener('blur', function () { setTimeout(cerrar, 150); });
    }

    function iniciarTodos() { document.querySelectorAll('[data-buscador-cliente]').forEach(iniciar); }
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', iniciarTodos); else iniciarTodos();
    window.iniciarBuscadoresCliente = iniciarTodos;
})();
