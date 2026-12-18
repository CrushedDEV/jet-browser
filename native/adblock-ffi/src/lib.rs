//! Capa C mínima sobre `adblock` (adblock-rust, el motor de bloqueo de Brave).
//! Todas las cadenas cruzan la frontera como UTF-8 (puntero + longitud) y las
//! respuestas se devuelven como cadenas C que hay que liberar con `ab_free_string`.

use adblock::lists::{FilterFormat, ParseOptions, RuleTypes};
use adblock::request::Request;
use adblock::resources::{PermissionMask, Resource};
use adblock::{Engine, FilterSet};
use std::ffi::{c_char, CString};
use std::panic::{catch_unwind, AssertUnwindSafe};

fn str_from<'a>(ptr: *const u8, len: usize) -> &'a str {
    if ptr.is_null() || len == 0 {
        return "";
    }
    let bytes = unsafe { std::slice::from_raw_parts(ptr, len) };
    std::str::from_utf8(bytes).unwrap_or("")
}

fn to_c(s: String) -> *mut c_char {
    CString::new(s.replace('\0', "")).map(|c| c.into_raw()).unwrap_or(std::ptr::null_mut())
}

// ---------------------------------------------------------------- construcción

#[no_mangle]
pub extern "C" fn ab_set_new() -> *mut FilterSet {
    Box::into_raw(Box::new(FilterSet::new(false)))
}

/// Añade una lista. `permission` = máscara de confianza (1 = listas de confianza
/// de uBO/Brave, que pueden usar scriptlets "trusted-*"). `hosts` = formato hosts.
#[no_mangle]
pub extern "C" fn ab_set_add(set: *mut FilterSet, text: *const u8, len: usize, permission: u8, hosts: bool) {
    if set.is_null() {
        return;
    }
    let set = unsafe { &mut *set };
    let text = str_from(text, len).to_owned();
    let opts = ParseOptions {
        format: if hosts { FilterFormat::Hosts } else { FilterFormat::Standard },
        rule_types: RuleTypes::All,
        permissions: PermissionMask::from_bits(permission),
    };
    let _ = catch_unwind(AssertUnwindSafe(|| {
        set.add_filter_list(text, opts);
    }));
}

/// Consume el FilterSet y devuelve un motor optimizado.
#[no_mangle]
pub extern "C" fn ab_set_build(set: *mut FilterSet) -> *mut Engine {
    if set.is_null() {
        return std::ptr::null_mut();
    }
    let set = unsafe { Box::from_raw(set) };
    match catch_unwind(AssertUnwindSafe(|| Engine::new_with_filter_set(*set))) {
        Ok(e) => Box::into_raw(Box::new(e)),
        Err(_) => std::ptr::null_mut(),
    }
}

#[no_mangle]
pub extern "C" fn ab_engine_free(engine: *mut Engine) {
    if !engine.is_null() {
        unsafe { drop(Box::from_raw(engine)) };
    }
}

// ---------------------------------------------------------------- caché binaria

#[no_mangle]
pub extern "C" fn ab_serialize(engine: *const Engine, out_len: *mut usize) -> *mut u8 {
    if engine.is_null() || out_len.is_null() {
        return std::ptr::null_mut();
    }
    let data = unsafe { &*engine }.serialize().into_boxed_slice();
    unsafe { *out_len = data.len() };
    Box::into_raw(data) as *mut u8
}

#[no_mangle]
pub extern "C" fn ab_free_bytes(ptr: *mut u8, len: usize) {
    if !ptr.is_null() {
        unsafe { drop(Box::from_raw(std::ptr::slice_from_raw_parts_mut(ptr, len))) };
    }
}

#[no_mangle]
pub extern "C" fn ab_deserialize(data: *const u8, len: usize) -> *mut Engine {
    if data.is_null() || len == 0 {
        return std::ptr::null_mut();
    }
    let bytes = unsafe { std::slice::from_raw_parts(data, len) };
    let result = catch_unwind(AssertUnwindSafe(|| {
        let mut e = Engine::default();
        e.deserialize(bytes).ok().map(|_| e)
    }));
    match result {
        Ok(Some(e)) => Box::into_raw(Box::new(e)),
        _ => std::ptr::null_mut(),
    }
}

/// Carga recursos (scriptlets + redirecciones) en el formato `resources.json` de Brave.
/// Devuelve el número de recursos cargados o -1.
#[no_mangle]
pub extern "C" fn ab_use_resources(engine: *mut Engine, json: *const u8, len: usize) -> i32 {
    if engine.is_null() {
        return -1;
    }
    let engine = unsafe { &mut *engine };
    // Entrada a entrada: un recurso defectuoso se descarta sin perder los demás.
    match serde_json::from_str::<Vec<serde_json::Value>>(str_from(json, len)) {
        Ok(vals) => {
            let res: Vec<Resource> = vals.into_iter().filter_map(|v| serde_json::from_value(v).ok()).collect();
            let n = res.len() as i32;
            engine.use_resources(res);
            n
        }
        Err(_) => -1,
    }
}

// ---------------------------------------------------------------- consultas

pub const AB_BLOCK: u32 = 1;
pub const AB_IMPORTANT: u32 = 2;
pub const AB_EXCEPTION: u32 = 4;
pub const AB_REDIRECT: u32 = 8;

/// Comprueba una petición de red. Si hay redirección (recurso neutro), se
/// devuelve en `out_redirect` como `data:` URL (liberar con `ab_free_string`).
#[no_mangle]
pub extern "C" fn ab_check(
    engine: *const Engine,
    url: *const u8,
    url_len: usize,
    source: *const u8,
    source_len: usize,
    req_type: *const u8,
    req_type_len: usize,
    out_redirect: *mut *mut c_char,
) -> u32 {
    if engine.is_null() {
        return 0;
    }
    let engine = unsafe { &*engine };
    let url = str_from(url, url_len);
    let source = str_from(source, source_len);
    let req_type = str_from(req_type, req_type_len);
    let r = catch_unwind(AssertUnwindSafe(|| {
        let request = match Request::new(url, source, req_type, "get") {
            Ok(r) => r,
            Err(_) => return 0u32,
        };
        let res = engine.check_network_request(&request);
        let mut flags = 0u32;
        if res.should_block() {
            flags |= AB_BLOCK;
        }
        if res.important {
            flags |= AB_IMPORTANT;
        }
        if res.exception.is_some() {
            flags |= AB_EXCEPTION;
        }
        if flags & AB_BLOCK != 0 {
            if let Some(redirect) = res.redirect {
                if !out_redirect.is_null() {
                    unsafe { *out_redirect = to_c(redirect) };
                    flags |= AB_REDIRECT;
                }
            }
        }
        flags
    }));
    r.unwrap_or(0)
}

#[derive(serde::Serialize)]
struct Cosmetic<'a> {
    hide: Vec<&'a String>,
    procedural: Vec<&'a String>,
    exceptions: Vec<&'a String>,
    script: &'a str,
    generichide: bool,
}

/// Recursos cosméticos de una URL: selectores a ocultar, filtros procedurales,
/// excepciones, scriptlets ya ensamblados y si se desactiva el ocultado genérico.
#[no_mangle]
pub extern "C" fn ab_url_cosmetic(engine: *const Engine, url: *const u8, len: usize) -> *mut c_char {
    if engine.is_null() {
        return std::ptr::null_mut();
    }
    let engine = unsafe { &*engine };
    let url = str_from(url, len);
    let r = catch_unwind(AssertUnwindSafe(|| {
        let res = engine.url_cosmetic_resources(url);
        let c = Cosmetic {
            hide: res.hide_selectors.iter().collect(),
            procedural: res.procedural_actions.iter().collect(),
            exceptions: res.exceptions.iter().collect(),
            script: &res.injected_script,
            generichide: res.generichide,
        };
        serde_json::to_string(&c).unwrap_or_default()
    }));
    to_c(r.unwrap_or_default())
}

#[derive(serde::Deserialize)]
struct ClassIdQuery {
    #[serde(default)]
    classes: Vec<String>,
    #[serde(default)]
    ids: Vec<String>,
    #[serde(default)]
    exceptions: std::collections::HashSet<String>,
}

/// Selectores genéricos que afectan a las clases/ids vistos en la página.
/// Entrada: `{"classes":[..],"ids":[..],"exceptions":[..]}`. Salida: array JSON.
#[no_mangle]
pub extern "C" fn ab_hidden_selectors(engine: *const Engine, json: *const u8, len: usize) -> *mut c_char {
    if engine.is_null() {
        return std::ptr::null_mut();
    }
    let engine = unsafe { &*engine };
    let r = catch_unwind(AssertUnwindSafe(|| {
        let q: ClassIdQuery = match serde_json::from_str(str_from(json, len)) {
            Ok(q) => q,
            Err(_) => return "[]".to_string(),
        };
        let sel = engine.hidden_class_id_selectors(&q.classes, &q.ids, &q.exceptions);
        serde_json::to_string(&sel).unwrap_or_else(|_| "[]".into())
    }));
    to_c(r.unwrap_or_else(|_| "[]".into()))
}

#[no_mangle]
pub extern "C" fn ab_free_string(s: *mut c_char) {
    if !s.is_null() {
        unsafe { drop(CString::from_raw(s)) };
    }
}
