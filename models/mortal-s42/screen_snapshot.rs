// SPDX-License-Identifier: AGPL-3.0-or-later
use super::item::{KawaItem, Sutehai};
use super::update::MoveType;
use super::{ActionCandidate, PlayerState};
use crate::mjai::Event;
use crate::tile::Tile;
use crate::must_tile;

use anyhow::{Result, ensure};
use pyo3::prelude::*;
use serde::Deserialize;

#[derive(Deserialize)]
struct RiverTile {
    tile: Tile,
    #[serde(default)]
    riichi: bool,
    #[serde(default)]
    from_hand: Option<bool>,
    #[serde(default)]
    claimed: bool,
}

#[derive(Deserialize)]
struct Meld {
    tiles: Vec<Tile>,
    open: bool,
}

#[derive(Deserialize)]
struct Snapshot {
    seat: u8,
    dealer: u8,
    round: u8,
    honba: u8,
    deposits: u8,
    scores: [i32; 4],
    remaining: u8,
    hand: Vec<Tile>,
    indicators: Vec<Tile>,
    rivers: [Vec<RiverTile>; 4],
    melds: [Vec<Meld>; 4],
    riichi: [bool; 4],
    discard: bool,
    draw: Option<Tile>,
    offer_seat: Option<u8>,
    forbidden: Vec<u8>,
}

fn see(state: &mut PlayerState, tile: Tile) -> Result<()> {
    if tile.is_aka() {
        ensure!(!state.akas_seen[tile.as_usize() - 34], "duplicate red tile {tile}");
    }
    state.witness_tile(tile)
}

fn add_meld(state: &mut PlayerState, seat: usize, meld: &Meld) -> Result<()> {
    ensure!((3..=4).contains(&meld.tiles.len()), "invalid meld size");
    let mut kinds: Vec<_> = meld.tiles.iter().map(|tile| tile.deaka().as_u8()).collect();
    kinds.sort_unstable();
    let kind = kinds[0];
    let triplet = kinds.iter().all(|&other| other == kind);
    let sequence = meld.open && kinds.len() == 3 && kind < 27 && kind % 9 <= 6
        && kinds[1] == kind + 1 && kinds[2] == kind + 2;
    ensure!(sequence || triplet && (meld.open || kinds.len() == 4), "invalid meld tiles");
    for &tile in &meld.tiles {
        see(state, tile)?;
        state.update_doras_owned(seat, tile);
    }
    if meld.open {
        state.fuuro_overview[seat].push(meld.tiles.iter().copied().collect());
    } else {
        state.ankan_overview[seat].push(must_tile!(kind));
    }
    if kinds.len() == 4 {
        state.kans_on_board += 1;
    }
    if seat == 0 {
        state.is_menzen &= !meld.open;
        match (meld.open, kinds.len(), sequence) {
            (false, _, _) => state.ankans.push(kind),
            (true, 4, _) => state.minkans.push(kind),
            (true, 3, true) => state.chis.push(kind),
            _ => state.pons.push(kind),
        }
    }
    Ok(())
}

fn from_snapshot(input: Snapshot) -> Result<PlayerState> {
    ensure!(input.seat < 4 && input.dealer < 4 && input.round < 12, "invalid seat or round");
    ensure!(input.remaining < 70 && (1..=5).contains(&input.indicators.len()), "invalid wall or indicators");
    ensure!(input.rivers.iter().all(|river| river.len() <= 24), "river too long");
    ensure!(input.melds.iter().all(|melds| melds.len() <= 4), "too many melds");
    ensure!(input.hand.len() + 3 * input.melds[0].len() == 13 + usize::from(input.discard), "invalid hand size");
    ensure!(input.draw.is_none() || input.discard, "unexpected draw");
    ensure!(!input.riichi[0] || !input.discard || input.draw.is_some(), "missing riichi draw");
    ensure!(input.forbidden.iter().all(|&tile| tile < 34), "invalid kuikae restriction");
    if let Some(seat) = input.offer_seat {
        ensure!((1..=3).contains(&seat) && !input.discard, "invalid discard offer");
    }

    let mut state = PlayerState::new(input.seat);
    state.kyoku = input.round % 4;
    state.bakaze = must_tile!(27 + input.round / 4);
    state.jikaze = must_tile!(27 + (4 - input.dealer) % 4);
    state.oya = input.dealer;
    state.is_all_last = input.round >= 7;
    state.honba = input.honba;
    state.kyotaku = input.deposits;
    state.scores = input.scores;
    state.riichi_declared = input.riichi;
    state.riichi_accepted = input.riichi;
    state.tiles_left = input.remaining;
    state.is_menzen = true;
    state.tehai_len_div3 = 4 - input.melds[0].len() as u8;
    state.at_turn = input.rivers[0].len() as u8;
    state.can_w_riichi = input.remaining >= 66 && input.rivers[0].is_empty()
        && input.melds.iter().all(Vec::is_empty);
    state.update_rank();
    state.pad_kawa_at_start();

    for tile in input.indicators {
        if tile.is_aka() {
            ensure!(!state.akas_seen[tile.as_usize() - 34], "duplicate red indicator");
        }
        state.add_dora_indicator(tile)?;
    }
    for (seat, melds) in input.melds.iter().enumerate() {
        for meld in melds {
            add_meld(&mut state, seat, meld)?;
        }
    }
    state.kans_on_board = state.kans_on_board.max(state.dora_indicators.len() as u8 - 1);
    ensure!(state.kans_on_board <= 4, "too many kans");
    ensure!(!input.riichi[0] || state.is_menzen, "open hand in riichi");

    let mut offer = None;
    for (seat, mut river) in input.rivers.into_iter().enumerate() {
        if input.offer_seat == Some(seat as u8) {
            let last = river.pop().ok_or_else(|| anyhow::anyhow!("missing offered tile"))?;
            ensure!(!last.claimed && !last.tile.is_unknown(), "invalid offered tile");
            offer = Some((seat as u8, last));
        }
        for row in river {
            let tile = row.tile;
            ensure!(!tile.is_unknown(), "unread discard");
            if !row.claimed {
                see(&mut state, tile)?;
            }
            let kind = tile.deaka().as_usize();
            let sutehai = Sutehai {
                tile,
                is_dora: state.dora_factor[kind] > 0,
                is_riichi: row.riichi,
                is_tedashi: row.from_hand.unwrap_or(false),
            };
            state.kawa[seat].push(Some(KawaItem { sutehai, chi_pon: None, kan: Default::default() }));
            state.kawa_overview[seat].push(tile);
            if sutehai.is_tedashi {
                state.last_tedashis[seat] = Some(sutehai);
            }
            if row.riichi {
                state.riichi_sutehais[seat] = Some(sutehai);
            }
            if seat == 0 {
                state.discarded_tiles[kind] = true;
            }
        }
    }

    let mut hand = input.hand;
    if let Some(drawn) = input.draw {
        let index = hand.iter().position(|&tile| tile == drawn)
            .ok_or_else(|| anyhow::anyhow!("drawn tile is absent"))?;
        hand.swap_remove(index);
    }
    for tile in hand {
        see(&mut state, tile)?;
        state.move_tile(tile, MoveType::Tsumo)?;
    }
    state.update_shanten();

    if let Some(drawn) = input.draw {
        if drawn.is_aka() {
            ensure!(!state.akas_seen[drawn.as_usize() - 34], "duplicate red draw");
        }
        state.update_waits_and_furiten();
        state.tiles_left += 1;
        state.update(&Event::Tsumo { actor: input.seat, pai: drawn })?;
    } else if input.discard {
        state.last_cans = ActionCandidate { target_actor: input.seat, can_discard: true, ..Default::default() };
        for kind in input.forbidden {
            state.forbidden_tiles[kind as usize] = true;
        }
        state.update_shanten_discards();
    } else {
        state.update_waits_and_furiten();
        if let Some((seat, row)) = offer {
            if row.riichi {
                state.riichi_declared[seat as usize] = true;
                state.riichi_accepted[seat as usize] = false;
            }
            if row.tile.is_aka() {
                ensure!(!state.akas_seen[row.tile.as_usize() - 34], "duplicate red offer");
            }
            state.update(&Event::Dahai { actor: (seat + input.seat) % 4,
                pai: row.tile, tsumogiri: !row.from_hand.unwrap_or(false) })?;
        }
    }
    Ok(state)
}

/// Encode a partial, public view without fabricating tile draws or throws.
#[pyfunction]
pub(super) fn state_from_screen(payload: &str) -> Result<PlayerState> {
    from_snapshot(serde_json::from_str(payload)?)
}
