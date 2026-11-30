/* =====================================================================
   Desplegables con búsqueda: <select data-buscable> recibe encima un campo
   de texto que filtra sus opciones mientras se escribe (útil cuando la lista
   crece: proveedores, ingredientes, empleados, pedidos...). Si queda una
   sola coincidencia, se selecciona automáticamente.
   ===================================================================== */
(function () {
    'use strict';
    function normalizar(s) { return (s || '').toLowerCase().normalize('NFD').replace(/[̀-ͯ]/g, ''); }

    function iniciar(select) {
        if (select.dataset.buscableListo) return;
        select.dataset.buscableListo = '1';
        var input = document.createElement('input');
        input.type = 'search';
        input.autocomplete = 'off';
        input.placeholder = select.getAttribute('data-buscable') || 'Escribe para buscar...';
        input.setAttribute('aria-label', 'Buscar en ' + ((select.labels && select.labels[0]) ? select.labels[0].textContent.trim() : 'la lista'));
        input.className = 'w-full h-10 px-md mb-1 bg-surface-container-lowest border border-outline-variant/40 rounded-lg font-body-md text-body-md text-on-surface';
        select.parentNode.insertBefore(input, select);
        var estado = document.createElement('span');
        estado.className = 'sr-only';
        estado.setAttribute('role', 'status');
        select.parentNode.insertBefore(estado, select.nextSibling);

        input.addEventListener('input', function () {
            var q = normalizar(input.value.trim());
            var visibles = [];
            Array.prototype.forEach.call(select.options, function (op) {
                if (!op.value) return; // marcador "-- Seleccione --"
                var coincide = !q || normalizar(op.text).indexOf(q) >= 0;
                op.hidden = !coincide;
                if (coincide) visibles.push(op);
            });
            estado.textContent = visibles.length + ' opción(es) encontrada(s).';
            if (visibles.length === 1 && !visibles[0].disabled && select.value !== visibles[0].value) {
                select.value = visibles[0].value;
                select.dispatchEvent(new Event('change', { bubbles: true }));
            }
        });
    }
    function iniciarTodos() { document.querySelectorAll('select[data-buscable]').forEach(iniciar); }
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', iniciarTodos); else iniciarTodos();
})();
