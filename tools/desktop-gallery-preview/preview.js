const $ = selector => document.querySelector(selector);
const icon = name => `<svg aria-hidden="true"><use href="#i-${name}"/></svg>`;
const escapeText = value => String(value ?? '').replace(/[&<>"']/g, char => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[char]));
const state = { items: [], category: 'all', favorites: new Set(), favoritesOnly: false, color: '', selected: null };
const colors = [{ label:'Blanco', value:'#e9e8df', match:/blanc|crema|marfil/i },{ label:'Beige', value:'#c4b494', match:/beige|arena|tierra|camel/i },{ label:'Azul', value:'#54718a', match:/azul|marino|índigo/i },{ label:'Verde', value:'#768463', match:/verde|oliva|caqui/i },{ label:'Gris', value:'#9a9d96', match:/gris/i },{ label:'Marrón', value:'#8c7059', match:/marr[oó]n|taupe|tostad/i },{ label:'Negro', value:'#414440', match:/negr/i },{ label:'Rojo', value:'#a06462', match:/rojo|burdeos|granate/i }];
const group = item => /bañ|bikini/i.test(item.category) ? 'swim' : /zapat|zapato|mocas|bota|sandalia|calzado/i.test(item.category) ? 'shoes' : /chaqueta|abrigo|cazadora|americana|chaleco|parka/i.test(item.category) ? 'outer' : /pantal|chino|vaquero|short|bermuda/i.test(item.category) ? 'bottom' : 'top';
const categoryName = item => item.category || 'Prenda';
function toast(message) { $('#toast').textContent = message; $('#toast').hidden = false; clearTimeout(toast.timer); toast.timer = setTimeout(() => $('#toast').hidden = true, 3700); }
function matches(item) {
  const query = $('#search').value.trim().toLocaleLowerCase('es');
  const color = colors.find(c => c.label === state.color);
  return (state.category === 'all' || group(item) === state.category) &&
    (!state.favoritesOnly || state.favorites.has(item.id)) &&
    (!query || `${item.brand} ${item.category} ${item.colors}`.toLocaleLowerCase('es').includes(query)) &&
    (!$('#filter-brand').value || item.brand === $('#filter-brand').value) &&
    (!$('#filter-size').value || item.size === $('#filter-size').value) &&
    (!$('#filter-availability').value || String(item.availability) === $('#filter-availability').value) &&
    (!color || color.match.test(item.colors || ''));
}
function render() {
  const items = state.items.filter(matches).sort((a,b) => $('#sort').value === 'brand' ? (a.brand || '').localeCompare(b.brand || '') : $('#sort').value === 'category' ? a.category.localeCompare(b.category) : b.id.localeCompare(a.id));
  $('#count').textContent = `${items.length} ${items.length === 1 ? 'prenda' : 'prendas'}${items.length !== state.items.length ? ` de ${state.items.length}` : ''}`;
  $('#gallery').classList.remove('loading');
  $('#gallery').innerHTML = items.map(item => `<article class="garment-card" data-id="${escapeText(item.id)}"><button class="card-open" aria-expanded="${state.selected === item.id}" aria-label="Ver ${escapeText(item.category)} ${escapeText(item.brand)}"><div class="card-photo"><img src="${item.image}" alt="${escapeText(item.category)} ${escapeText(item.colors)}" loading="lazy" width="480" height="600">${item.availability === 1 ? '<span class="status-pill">En lavado</span>' : item.availability === 2 ? '<span class="status-pill">En reparación</span>' : ''}</div><div class="card-text"><span class="card-title">${escapeText(item.brand || item.category)}</span><span class="card-subtitle">${[item.brand ? item.category : null, item.colors || 'Color pendiente'].filter(Boolean).map(escapeText).join(' · ')}</span></div></button><button class="card-favorite" aria-label="${state.favorites.has(item.id) ? 'Quitar de favoritas' : 'Añadir a favoritas'}" aria-pressed="${state.favorites.has(item.id)}">${icon('heart')}</button></article>`).join('');
  $('#empty').hidden = items.length !== 0;
  $('#filter-dot').hidden = !($('#filter-brand').value || $('#filter-size').value || $('#filter-availability').value || state.color);
  document.querySelectorAll('.garment-card').forEach(card => {
    card.querySelector('.card-open').onclick = () => openDetail(card.dataset.id);
    card.querySelector('.card-favorite').onclick = () => { state.favorites.has(card.dataset.id) ? state.favorites.delete(card.dataset.id) : state.favorites.add(card.dataset.id); render(); };
  });
}
function detailContent(item, tab) {
  if (tab === 'outfit') {
    const options = state.items.filter(candidate => group(candidate) !== group(item) && candidate.availability === 0).slice(0,4);
    return `<p class="detail-note">Vista de la composición. Las recomendaciones reales se conectarán al implementar el diseño.</p><div class="outfit-preview">${options.map(option => `<img src="${option.image}" alt="${escapeText(option.category)}">`).join('')}</div>`;
  }
  if (tab === 'activity') return '<p class="detail-note">Aquí verás sus usos, el coste por uso y los conjuntos en los que aparece. Esta maqueta no registra actividad.</p>';
  const foundColor = colors.find(color => color.match.test(item.colors || ''));
  const fact = (label,value,wide=false) => `<div class="fact${wide ? ' wide' : ''}"><dt>${label}</dt><dd>${value}</dd></div>`;
  return `<dl class="facts">${fact('Tipo',escapeText(item.category))}${fact('Talla',escapeText(item.size || 'Sin completar'))}${fact('Color',`${foundColor ? `<span class="swatch" style="background:${foundColor.value}"></span>` : ''}${escapeText(item.colors || 'Sin completar')}`,true)}${fact('Precio',item.price == null ? 'Sin completar' : new Intl.NumberFormat('es-ES',{style:'currency',currency:'EUR'}).format(item.price))}${fact('Estado',escapeText(['Por confirmar','Nuevo','Muy bueno','Bueno','Usado'][item.condition] || 'Registrado'))}${fact('Tejido',escapeText(item.materials || 'Sin completar'),true)}${fact('Temporada',escapeText(item.season || 'Sin completar'),true)}</dl><div class="detail-action"><button class="button secondary" id="detail-edit">${icon('edit')}Editar</button><button class="button primary" id="detail-outfit">${icon('shirt')}Combinar</button></div>`;
}
function openDetail(id, tab='info') {
  const item = state.items.find(item => item.id === id); if (!item) return;
  state.selected = id;
  $('#detail').hidden = false;
  $('#detail').innerHTML = `<div class="detail-header"><span>${escapeText(item.category.toLocaleUpperCase('es'))}</span><button id="detail-close" class="icon-button" aria-label="Cerrar ficha">${icon('close')}</button></div><div class="detail-image"><img src="${item.image}" alt="${escapeText(item.category)}"></div><div class="detail-title-row"><div><h2>${escapeText(item.brand || item.category)}</h2><p class="detail-subtitle">${escapeText(item.category)} · ${escapeText(item.size || 'Talla pendiente')}</p></div><button class="icon-button" id="detail-favorite" aria-label="Marcar favorita">${icon('heart')}</button></div><div class="detail-tabs" role="tablist" aria-label="Información de la prenda"><button role="tab" data-tab="info" aria-selected="${tab==='info'}" class="${tab==='info'?'active':''}">Información</button><button role="tab" data-tab="outfit" aria-selected="${tab==='outfit'}" class="${tab==='outfit'?'active':''}">Conjunto</button><button role="tab" data-tab="activity" aria-selected="${tab==='activity'}" class="${tab==='activity'?'active':''}">Actividad</button></div><section role="tabpanel">${detailContent(item,tab)}</section>`;
  $('#detail-close').onclick = closeDetail;
  $('#detail-favorite').onclick = () => { state.favorites.has(id) ? state.favorites.delete(id) : state.favorites.add(id); render(); toast('Favorita cambiada solo en la maqueta.'); };
  document.querySelectorAll('[data-tab]').forEach(button => button.onclick = () => openDetail(id,button.dataset.tab));
  if ($('#detail-edit')) $('#detail-edit').onclick = () => toast('La edición real llegará con la implementación. Tu inventario sigue intacto.');
  if ($('#detail-outfit')) $('#detail-outfit').onclick = () => openDetail(id,'outfit');
  render();
}
function closeDetail() { const id=state.selected; state.selected=null; $('#detail').hidden=true; render(); document.querySelector(`[data-id="${id}"] .card-open`)?.focus({preventScroll:true}); }
function openFilters(open) { $('#filters').hidden=!open; $('#filter-backdrop').hidden=!open; (open ? $('#filter-close') : $('#filter-open')).focus(); }
function reset() { $('#search').value=''; for(const name of ['brand','size','availability']) $(`#filter-${name}`).value=''; state.color=''; state.category='all'; state.favoritesOnly=false; $('#favorites').setAttribute('aria-pressed','false'); document.querySelectorAll('[data-category]').forEach(button=>{button.classList.toggle('active',button.dataset.category==='all');button.setAttribute('aria-pressed',String(button.dataset.category==='all'));}); document.querySelectorAll('.color-option').forEach(button=>button.classList.remove('active')); render(); }
$('#search').oninput=render; $('#sort').onchange=render;
$('#favorites').onclick=()=>{state.favoritesOnly=!state.favoritesOnly;$('#favorites').setAttribute('aria-pressed',String(state.favoritesOnly));render();};
$('#filter-open').onclick=()=>openFilters(true);$('#filter-close').onclick=()=>openFilters(false);$('#filter-apply').onclick=()=>openFilters(false);$('#filter-backdrop').onclick=()=>openFilters(false);
$('#reset').onclick=reset;$('#reset-empty').onclick=reset;
$('#collapse').onclick=()=>{const collapsed=$('.app-shell').classList.toggle('collapsed');$('#collapse').setAttribute('aria-label',collapsed?'Expandir menú':'Plegar menú');};
$('#add').onclick=()=>toast('Esta es la propuesta visual. Añadir prendas se conectará en la app de escritorio.');
document.querySelectorAll('[data-preview-nav]').forEach(button=>button.onclick=()=>toast(`La siguiente fase adaptará ${button.dataset.previewNav} a este mismo diseño.`));
document.querySelectorAll('[data-category]').forEach(button=>button.onclick=()=>{state.category=button.dataset.category;document.querySelectorAll('[data-category]').forEach(other=>{other.classList.toggle('active',other===button);other.setAttribute('aria-pressed',String(other===button));});render();});
document.querySelectorAll('[data-density]').forEach(button=>button.onclick=()=>{document.documentElement.style.setProperty('--card-min',({small:'145px',medium:'172px',large:'220px'})[button.dataset.density]);document.querySelectorAll('[data-density]').forEach(other=>{other.classList.toggle('active',other===button);other.setAttribute('aria-pressed',String(other===button));});});
document.addEventListener('keydown',event=>{if(event.ctrlKey&&event.key.toLowerCase()==='k'){event.preventDefault();$('#search').focus();}if(event.key==='Escape'){if(!$('#filters').hidden)openFilters(false);else if(!$('#detail').hidden)closeDetail();}});
const query = new URLSearchParams(location.search);
if(query.get('state')==='loading') { $('#gallery').classList.add('loading'); $('#gallery').innerHTML=Array.from({length:15},()=>'<div><div class="skeleton-card"></div><div class="loading-label"></div><div class="loading-subtitle"></div></div>').join(''); }
else {
  try {
    state.items=window.previewCatalog || [];
    for(const name of ['brand','size']){const select=$(`#filter-${name}`);[...new Set(state.items.map(item=>item[name]).filter(Boolean))].sort((a,b)=>a.localeCompare(b)).forEach(value=>select.add(new Option(value,value)));select.onchange=render;}
    $('#filter-availability').onchange=render;
    $('#filter-colors').innerHTML=colors.map(color=>`<button class="color-option" data-color="${color.label}"><span class="swatch" style="background:${color.value}"></span>${color.label}</button>`).join('');
    document.querySelectorAll('[data-color]').forEach(button=>button.onclick=()=>{state.color=state.color===button.dataset.color?'':button.dataset.color;document.querySelectorAll('[data-color]').forEach(other=>other.classList.toggle('active',state.color===other.dataset.color));render();});
    if(query.get('state')==='empty')$('#search').value='sin coincidencias';
    render();
    if(query.has('detail'))openDetail(query.get('detail'));
  } catch { $('#count').textContent='No se pudo abrir la colección de muestra.'; }
}
