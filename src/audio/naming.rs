//! Windows 10/11 audio policy interface. The public endpoint property store
//! is read-only. Keep this undocumented COM extension optional and isolated.
//! ABI reference: AudioDeviceCmdlets/SOURCE/IPolicyConfig.cs (F8679F50).
use super::*;
use std::ffi::c_void;
use windows::{
    Win32::{
        Foundation::PROPERTYKEY,
        System::{
            Com::StructuredStorage::{PROPVARIANT, PropVariantChangeType},
            Variant::VT_LPWSTR,
        },
    },
    core::{GUID, HRESULT, IUnknown_Vtbl, Interface, PCWSTR},
};

#[repr(transparent)]
#[derive(Clone)]
struct Policy(windows::core::IUnknown);
// SAFETY: transparent COM pointer, IUnknown prefix and fixed IID for this ABI.
unsafe impl Interface for Policy {
    type Vtable = PolicyVtable;
    const IID: GUID = GUID::from_u128(0xf8679f50_850a_41cf_9c72_430f290290c8);
}
const CLIENT: GUID = GUID::from_u128(0x870af99c_171d_4f9e_af0d_e63df40c2bc9);
#[repr(C)]
struct PolicyVtable {
    base: IUnknown_Vtbl,
    // Mix/device format, processing period and share mode.
    unused: [usize; 8],
    get: unsafe extern "system" fn(
        *mut c_void,
        PCWSTR,
        i32,
        *const PROPERTYKEY,
        *mut PROPVARIANT,
    ) -> HRESULT,
    set: unsafe extern "system" fn(
        *mut c_void,
        PCWSTR,
        i32,
        *const PROPERTYKEY,
        *const PROPVARIANT,
    ) -> HRESULT,
}

const NAME: &str = "Fader Microphone";

fn write_label(dev: &IMMDevice, current: &str) -> WinResult<()> {
    unsafe {
        let policy: Policy = CoCreateInstance(&CLIENT, None, CLSCTX_INPROC_SERVER)?;
        let id = dev.GetId()?;
        let mut old = PROPVARIANT::default();
        let key = &PKEY_Device_DeviceDesc;
        // Check that the policy client sees the same recording endpoint and
        // label as MMDevice before changing only its description.
        let result = (|| -> WinResult<()> {
            (policy.vtable().get)(policy.as_raw(), PCWSTR(id.0), 0, key, &mut old).ok()?;
            if old.vt() != VT_LPWSTR
                || old.Anonymous.Anonymous.Anonymous.pwszVal.to_string()? != current
            {
                return Err(windows::core::Error::from_hresult(
                    windows::Win32::Foundation::E_FAIL,
                ));
            }
            let mut value = PROPVARIANT::default();
            PropVariantChangeType(
                &mut value,
                &PROPVARIANT::from(NAME),
                Default::default(),
                VT_LPWSTR,
            )?;
            (policy.vtable().set)(policy.as_raw(), PCWSTR(id.0), 0, key, &value).ok()
        })();
        CoTaskMemFree(Some(id.0.cast()));
        result
    }
}

pub fn apply() -> Result<(), String> {
    let _com = Apartment::enter().map_err(|e| e.to_string())?;
    let mut matches = endpoints(true)
        .map_err(|e| e.to_string())?
        .into_iter()
        .filter(|(_, _, dev)| {
            property(dev, &PKEY_DeviceInterface_FriendlyName)
                .is_ok_and(|adapter| adapter.eq_ignore_ascii_case("VB-Audio Virtual Cable"))
        });
    let Some((_, _, dev)) = matches.next() else {
        return Ok(());
    };
    if matches.next().is_some() {
        return Err("Multiple VB-CABLE recording devices".into());
    }
    let current = property(&dev, &PKEY_Device_DeviceDesc).map_err(|e| e.to_string())?;
    if current == NAME {
        return Ok(());
    }
    write_label(&dev, &current).map_err(|e| format!("VB-CABLE · {e}"))?;
    for _ in 0..12 {
        if property(&dev, &PKEY_Device_DeviceDesc).is_ok_and(|v| v == NAME)
            && property(&dev, &PKEY_Device_FriendlyName)
                .is_ok_and(|v| v == NAME || v.starts_with(&format!("{NAME} (")))
        {
            return Ok(());
        }
        std::thread::sleep(std::time::Duration::from_millis(25));
    }
    Err("Windows did not confirm the VB-CABLE name".into())
}
