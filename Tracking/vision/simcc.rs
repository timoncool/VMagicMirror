//! Optional CPU postprocessor for the two SimCC outputs in fixtures.json.
//! Input: one ROI, x and y logits, layout [1, K, 2 * input_axis_length].
//! Output is 2D in source image pixels. Never infer z or fabricate missing joints.

#[derive(Debug, Clone, Copy, PartialEq)]
pub struct Joint {
    pub x: f32,
    pub y: f32,
    /// Minimum of the two axis peaks; not a calibrated probability.
    pub score: f32,
}

#[derive(Clone, Copy)]
pub enum Model {
    Hand21,
    WholeBody133,
}

#[derive(Clone, Copy)]
pub struct Affine {
    /// Inverse of the 2x3 crop transform, including rotation/padding.
    pub to_source: [[f32; 3]; 2],
    pub width: u32,
    pub height: u32,
}

fn peak(row: &[f32]) -> Option<(f32, f32)> {
    let mut best = (0.0, f32::NEG_INFINITY);
    for (i, &score) in row.iter().enumerate() {
        if !score.is_finite() {
            return None;
        }
        if score > best.1 {
            best = (i as f32 * 0.5, score);
        }
    }
    Some(best)
}

/// An invalid batch returns None; an invalid joint clears just that slot.
/// Caller supplies the score threshold, the inverse crop and storage for all K joints.
pub fn decode(
    model: Model,
    xs: &[f32],
    ys: &[f32],
    crop: Affine,
    min_score: f32,
    out: &mut [Option<Joint>],
) -> Option<()> {
    let (k, nx, ny) = match model {
        Model::Hand21 => (21, 512, 512),
        Model::WholeBody133 => (133, 576, 768),
    };
    out.fill(None);
    if out.len() != k
        || xs.len() != k * nx
        || ys.len() != k * ny
        || !min_score.is_finite()
        || min_score < 0.0
        || crop.width == 0
        || crop.height == 0
    {
        return None;
    }
    let [[a, b, c], [d, e, f]] = crop.to_source;
    let det = a * e - b * d;
    if !det.is_finite() || det == 0.0 || !c.is_finite() || !f.is_finite() {
        return None;
    }
    for ((sx, sy), joint) in xs.chunks_exact(nx).zip(ys.chunks_exact(ny)).zip(out) {
        if let (Some((u, vx)), Some((v, vy))) = (peak(sx), peak(sy)) {
            let x = a * u + b * v + c;
            let y = d * u + e * v + f;
            let score = vx.min(vy);
            if score > 0.0
                && score >= min_score
                && (0.0..crop.width as f32).contains(&x)
                && (0.0..crop.height as f32).contains(&y)
            {
                *joint = Some(Joint { x, y, score });
            }
        }
    }
    Some(())
}

#[cfg(test)]
mod tests {
    use super::*;
    const CROP: Affine = Affine {
        to_source: [[0.0, -2.0, 50.0], [2.0, 0.0, 1.0]],
        width: 300,
        height: 600,
    };

    #[test]
    fn hand_applies_inverse_crop_and_rejects_bad_peaks() {
        let mut out = [None; 21];
        let mut x = vec![0.; 21 * 512];
        let mut y = x.clone();
        x[11] = 0.9;
        y[15] = 0.8;
        x[512 + 1] = f32::NAN;
        x[512 + 2] = 1.0;
        y[512 + 2] = 1.0;
        x[1024 + 1] = 0.9;
        y[1024 + 51] = 1.0; // outside source
        x[1536] = 0.2;
        y[1536] = 0.9;
        decode(Model::Hand21, &x, &y, CROP, 0.5, &mut out).unwrap();
        assert_eq!(
            out[0],
            Some(Joint {
                x: 35.,
                y: 12.,
                score: 0.8
            })
        );
        assert!(out[1..].iter().all(Option::is_none));
        assert!(decode(Model::Hand21, &x[1..], &y, CROP, 0.5, &mut out).is_none());
        assert!(out[0].is_none());
    }

    #[test]
    fn whole_body_has_distinct_axis_strides() {
        let mut out = [None; 133];
        let mut x = vec![0.; 133 * 576];
        let mut y = vec![0.; 133 * 768];
        x[132 * 576 + 575] = 1.;
        y[132 * 768 + 8] = 1.;
        decode(Model::WholeBody133, &x, &y, CROP, 0., &mut out).unwrap();
        assert_eq!(
            out[132],
            Some(Joint {
                x: 42.,
                y: 576.,
                score: 1.
            })
        );
    }
}
