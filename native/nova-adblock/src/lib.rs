//! Puente C-ABI sobre el motor de bloqueo de Brave (`adblock`) para NovaExplorer.
//!
//! Convenciones:
//! * Todas las cadenas son UTF-8. Las cadenas devueltas (`*mut c_char`) se liberan con `nova_free_string`.
//! * Los buffers devueltos (`*mut u8` + longitud) se liberan con `nova_free_buf`.
//! * Ninguna función deja escapar un panic hacia C#.

use adblock::lists::{FilterSet, ParseOptions};
use adblock::request::Request;
use adblock::resources::Resource;
use adblock::Engine;
use std::collections::HashSet;
use std::ffi::{c_char, CString};
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::sync::Mutex;

pub struct Handle {
    engine: Mutex<Engine>,
}

pub const FLAG_BLOCK: i32 = 1;
pub const FLAG_REDIRECT: i32 = 2;
pub const FLAG_EXCEPTION: i32 = 4;
pub const FLAG_REWRITTEN: i32 = 8;

unsafe fn text<'a>(ptr: *const u8, len: usize) -> Option<&'a str> {
    if ptr.is_null() {
        return None;
    }
    std::str::from_utf8(std::slice::from_raw_parts(ptr, len)).ok()
}

unsafe fn cstr<'a>(ptr: *const c_char) -> Option<&'a str> {
    if ptr.is_null() {
        return None;
    }
    std::ffi::CStr::from_ptr(ptr).to_str().ok()
}

fn to_c(s: String) -> *mut c_char {
    // Una cadena con NUL interior no es representable: se descarta.
    CString::new(s).map(CString::into_raw).unwrap_or(std::ptr::null_mut())
}

fn boxed(engine: Engine) -> *mut Handle {
    Box::into_raw(Box::new(Handle { engine: Mutex::new(engine) }))
}

/// Crea un motor a partir de listas de filtros (formato ABP/uBO) concatenadas.
/// `hosts_text` admite listas en formato hosts (puede ser nulo).
#[no_mangle]
pub unsafe extern "C" fn nova_engine_create(
    lists: *const u8,
    lists_len: usize,
    hosts: *const u8,
    hosts_len: usize,
) -> *mut Handle {
    catch_unwind(AssertUnwindSafe(|| {
        let Some(lists) = text(lists, lists_len) else { return std::ptr::null_mut() };
        let mut set = FilterSet::new(false);
        set.add_filters(lists.lines(), ParseOptions::default());
        if let Some(h) = text(hosts, hosts_len) {
            let opts = ParseOptions { format: adblock::lists::FilterFormat::Hosts, ..Default::default() };
            set.add_filters(h.lines(), opts);
        }
        let engine = Engine::from_filter_set(set, true);
        boxed(engine)
    }))
    .unwrap_or(std::ptr::null_mut())
}

/// Restaura un motor desde la caché binaria generada por `nova_engine_serialize`.
#[no_mangle]
pub unsafe extern "C" fn nova_engine_deserialize(data: *const u8, len: usize) -> *mut Handle {
    catch_unwind(AssertUnwindSafe(|| {
        if data.is_null() {
            return std::ptr::null_mut();
        }
        let mut engine = Engine::default();
        match engine.deserialize(std::slice::from_raw_parts(data, len)) {
            Ok(()) => boxed(engine),
            Err(_) => std::ptr::null_mut(),
        }
    }))
    .unwrap_or(std::ptr::null_mut())
}

#[no_mangle]
pub unsafe extern "C" fn nova_engine_serialize(h: *mut Handle, out_len: *mut usize) -> *mut u8 {
    catch_unwind(AssertUnwindSafe(|| {
        let Some(h) = h.as_ref() else { return std::ptr::null_mut() };
        let Ok(bytes) = h.engine.lock().unwrap().serialize() else { return std::ptr::null_mut() };
        let boxed: Box<[u8]> = bytes.into_boxed_slice();
        *out_len = boxed.len();
        Box::into_raw(boxed) as *mut u8
    }))
    .unwrap_or(std::ptr::null_mut())
}

/// Carga los recursos (scriptlets y redirecciones) desde un JSON con formato brave/adblock-resources.
/// Devuelve el número de recursos cargados, o -1 si el JSON no es válido.
#[no_mangle]
pub unsafe extern "C" fn nova_engine_set_resources(h: *mut Handle, json: *const u8, len: usize) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let (Some(h), Some(json)) = (h.as_ref(), text(json, len)) else { return -1 };
        let Ok(resources) = serde_json::from_str::<Vec<Resource>>(json) else { return -1 };
        let n = resources.len() as i32;
        h.engine.lock().unwrap().use_resources(resources);
        n
    }))
    .unwrap_or(-1)
}

/// Evalúa una petición de red. Devuelve una combinación de FLAG_*.
/// `out_redirect` / `out_rewritten` reciben cadenas (liberar con `nova_free_string`) solo cuando aplica.
#[no_mangle]
pub unsafe extern "C" fn nova_engine_check(
    h: *mut Handle,
    url: *const c_char,
    source_url: *const c_char,
    request_type: *const c_char,
    out_redirect: *mut *mut c_char,
    out_rewritten: *mut *mut c_char,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let (Some(h), Some(url), Some(src), Some(rt)) =
            (h.as_ref(), cstr(url), cstr(source_url), cstr(request_type))
        else {
            return 0;
        };
        let Ok(req) = Request::new(url, src, rt) else { return 0 };
        let r = h.engine.lock().unwrap().check_network_request(&req);
        let mut flags = 0;
        if r.matched {
            flags |= FLAG_BLOCK;
        }
        if r.exception.is_some() {
            flags |= FLAG_EXCEPTION;
        }
        if let Some(red) = r.redirect {
            flags |= FLAG_REDIRECT;
            if !out_redirect.is_null() {
                *out_redirect = to_c(red);
            }
        }
        if let Some(rw) = r.rewritten_url {
            flags |= FLAG_REWRITTEN;
            if !out_rewritten.is_null() {
                *out_rewritten = to_c(rw);
            }
        }
        flags
    }))
    .unwrap_or(0)
}

/// Recursos cosmeticos de una URL, como JSON:
/// `{"hide":[...],"exceptions":[...],"script":"...","generichide":bool}`
#[no_mangle]
pub unsafe extern "C" fn nova_engine_cosmetic(h: *mut Handle, url: *const c_char) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        let (Some(h), Some(url)) = (h.as_ref(), cstr(url)) else { return std::ptr::null_mut() };
        let r = h.engine.lock().unwrap().url_cosmetic_resources(url);
        let mut hide: Vec<String> = r.hide_selectors.into_iter().collect();
        hide.sort_unstable();
        let mut exceptions: Vec<String> = r.exceptions.into_iter().collect();
        exceptions.sort_unstable();
        to_c(
            serde_json::json!({
                "hide": hide,
                "exceptions": exceptions,
                "script": r.injected_script,
                "generichide": r.generichide,
            })
            .to_string(),
        )
    }))
    .unwrap_or(std::ptr::null_mut())
}

/// Selectores genéricos para las clases/ids vistos en la página. Entradas y salida son arrays JSON.
#[no_mangle]
pub unsafe extern "C" fn nova_engine_generic(
    h: *mut Handle,
    classes_json: *const c_char,
    ids_json: *const c_char,
    exceptions_json: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        let (Some(h), Some(c), Some(i), Some(e)) =
            (h.as_ref(), cstr(classes_json), cstr(ids_json), cstr(exceptions_json))
        else {
            return std::ptr::null_mut();
        };
        let (Ok(classes), Ok(ids), Ok(exc)) = (
            serde_json::from_str::<Vec<String>>(c),
            serde_json::from_str::<Vec<String>>(i),
            serde_json::from_str::<Vec<String>>(e),
        ) else {
            return std::ptr::null_mut();
        };
        let exc: HashSet<String> = exc.into_iter().collect();
        let sel = h.engine.lock().unwrap().hidden_class_id_selectors(classes, ids, &exc);
        to_c(serde_json::to_string(&sel).unwrap_or_else(|_| "[]".into()))
    }))
    .unwrap_or(std::ptr::null_mut())
}

#[no_mangle]
pub unsafe extern "C" fn nova_free_string(s: *mut c_char) {
    if !s.is_null() {
        drop(CString::from_raw(s));
    }
}

#[no_mangle]
pub unsafe extern "C" fn nova_free_buf(p: *mut u8, len: usize) {
    if !p.is_null() {
        drop(Box::from_raw(std::ptr::slice_from_raw_parts_mut(p, len)));
    }
}

#[no_mangle]
pub unsafe extern "C" fn nova_engine_free(h: *mut Handle) {
    if !h.is_null() {
        drop(Box::from_raw(h));
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ffi::CString;

    const RULES: &str = "||ads.example.com^\n||tracker.net^$third-party\n@@||ads.example.com/ok^\nexample.org##.banner\n";

    fn engine() -> *mut Handle {
        unsafe { nova_engine_create(RULES.as_ptr(), RULES.len(), std::ptr::null(), 0) }
    }

    fn check(h: *mut Handle, url: &str, src: &str, ty: &str) -> i32 {
        let (u, s, t) = (CString::new(url).unwrap(), CString::new(src).unwrap(), CString::new(ty).unwrap());
        unsafe {
            nova_engine_check(h, u.as_ptr(), s.as_ptr(), t.as_ptr(), std::ptr::null_mut(), std::ptr::null_mut())
        }
    }

    #[test]
    fn blocks_and_allows() {
        let h = engine();
        assert!(!h.is_null());
        assert_eq!(check(h, "https://ads.example.com/a.js", "https://site.com/", "script") & FLAG_BLOCK, FLAG_BLOCK);
        assert_eq!(check(h, "https://ads.example.com/ok/a.js", "https://site.com/", "script") & FLAG_BLOCK, 0);
        assert_eq!(check(h, "https://tracker.net/p.gif", "https://site.com/", "image") & FLAG_BLOCK, FLAG_BLOCK);
        // first-party: la regla $third-party no aplica
        assert_eq!(check(h, "https://tracker.net/p.gif", "https://tracker.net/", "image") & FLAG_BLOCK, 0);
        assert_eq!(check(h, "https://good.com/a.js", "https://site.com/", "script"), 0);
        unsafe { nova_engine_free(h) };
    }

    #[test]
    fn cosmetic_json_and_roundtrip_cache() {
        let h = engine();
        let url = CString::new("https://example.org/page").unwrap();
        unsafe {
            let p = nova_engine_cosmetic(h, url.as_ptr());
            let json = std::ffi::CStr::from_ptr(p).to_str().unwrap().to_string();
            nova_free_string(p);
            assert!(json.contains(".banner"), "{json}");

            let mut len = 0usize;
            let buf = nova_engine_serialize(h, &mut len);
            assert!(!buf.is_null() && len > 0);
            let h2 = nova_engine_deserialize(buf, len);
            assert!(!h2.is_null());
            assert_eq!(check(h2, "https://ads.example.com/a.js", "https://site.com/", "script") & FLAG_BLOCK, FLAG_BLOCK);
            nova_free_buf(buf, len);
            nova_engine_free(h2);
            nova_engine_free(h);
        }
    }

    #[test]
    fn template_scriptlet_is_injected_with_arguments() {
        let rules = "example.com##+js(my-set, novaTest, 42)
";
        let h = unsafe { nova_engine_create(rules.as_ptr(), rules.len(), std::ptr::null(), 0) };
        // content = base64("window['{{1}}']={{2}};")
        let json = r#"[{"name":"my-set.js","aliases":[],"kind":"template","content":"d2luZG93Wyd7ezF9fSddPXt7Mn19Ow=="}]"#;
        let n = unsafe { nova_engine_set_resources(h, json.as_ptr(), json.len()) };
        assert_eq!(n, 1);
        let url = CString::new("https://example.com/").unwrap();
        unsafe {
            let c = nova_engine_cosmetic(h, url.as_ptr());
            let out = std::ffi::CStr::from_ptr(c).to_str().unwrap().to_string();
            nova_free_string(c);
            assert!(out.contains("window['novaTest']=42;"), "{out}");
            nova_engine_free(h);
        }
    }

    #[test]
    fn invalid_inputs_do_not_crash() {
        unsafe {
            assert_eq!(nova_engine_check(std::ptr::null_mut(), std::ptr::null(), std::ptr::null(), std::ptr::null(), std::ptr::null_mut(), std::ptr::null_mut()), 0);
            assert!(nova_engine_deserialize([1u8, 2, 3].as_ptr(), 3).is_null());
            nova_engine_free(std::ptr::null_mut());
        }
    }
}
