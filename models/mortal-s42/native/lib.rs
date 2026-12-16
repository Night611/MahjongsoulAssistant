// SPDX-License-Identifier: AGPL-3.0-or-later

// The staged crate exposes a C ABI over the upstream public-board encoder.
#![allow(dead_code)]

mod algo;
mod array;
mod chi_type;
mod consts;
mod hand;
mod macros;
mod mjai;
mod rankings;
mod state;
mod tile;
mod vec_ops;

use std::panic::catch_unwind;
use std::slice;

#[unsafe(no_mangle)]
pub extern "C" fn riichi_encoder_warm_up() -> i32 {
    catch_unwind(|| {
        algo::shanten::ensure_init();
        algo::agari::ensure_init();
        0
    })
    .unwrap_or(-1)
}

/// Encode S42 observations from a UTF-8 snapshot. Stages 0, 1 and 2 are
/// the initial decision, the discard after declaring riichi, and kan tile selection.
///
/// # Safety
/// Pointers must address valid, non-overlapping buffers for their specified lengths.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn riichi_encode(
    json: *const u8,
    json_len: usize,
    stage: u8,
    observation: *mut f32,
    observation_len: usize,
    legal: *mut u8,
    legal_len: usize,
) -> i32 {
    let dimensions = consts::obs_shape(4);
    if json.is_null()
        || json_len == 0
        || json_len > 65_536
        || observation.is_null()
        || observation_len != dimensions.0 * dimensions.1
        || legal.is_null()
        || legal_len != consts::ACTION_SPACE
        || stage > 2
    {
        return 2;
    }
    catch_unwind(|| {
        // The C ABI caller supplies the exact lengths checked above.
        let json = unsafe { slice::from_raw_parts(json, json_len) };
        let Ok((features, actions)) = state::encode_screen(json, stage) else {
            return 1;
        };
        let Some(features) = features.as_slice() else {
            return 2;
        };
        if features.len() != observation_len || actions.len() != legal_len {
            return 2;
        }
        // Output pointers remain live throughout the call and do not alias the input.
        unsafe {
            slice::from_raw_parts_mut(observation, observation_len).copy_from_slice(features);
            for (dest, allowed) in slice::from_raw_parts_mut(legal, legal_len).iter_mut().zip(actions) {
                *dest = u8::from(allowed);
            }
        }
        0
    })
    .unwrap_or(-1)
}
