// SPDX-License-Identifier: AGPL-3.0-or-later

use ndarray::{Array1, Array2};

/// Encode a partial, public view without fabricating tile draws or throws.
pub(crate) fn encode_screen(json: &[u8], stage: u8) -> Result<(Array2<f32>, Array1<bool>)> {
    let payload = serde_json::from_slice(json)?;
    let mut state = from_snapshot(payload)?;
    if stage == 1 {
        state.update(&Event::Reach { actor: state.player_id() })?;
    }
    Ok(state.encode_obs(4, stage == 2))
}
