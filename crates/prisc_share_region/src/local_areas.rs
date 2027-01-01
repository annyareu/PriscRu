//! Immutable snapshots across the UI/graphics threads. Coordinates are desktop capture units.
use std::sync::{Arc, LazyLock, Mutex};

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Area { pub x:i32, pub y:i32, pub w:u32, pub h:u32 }
#[derive(Clone,Default)]
pub struct Snapshot { pub view: Option<Area>, pub ready_after_ns:u64, pub areas: Arc<[Area]> }
static STATE: LazyLock<Mutex<Snapshot>>=LazyLock::new(||Mutex::new(Snapshot::default()));
static ACTIVE:std::sync::atomic::AtomicBool=std::sync::atomic::AtomicBool::new(false);
pub fn active_snapshot()->Option<Snapshot>{
    if !ACTIVE.load(std::sync::atomic::Ordering::Acquire) {return None;}
    let snapshot=STATE.lock().unwrap_or_else(|e|e.into_inner()).clone();
    (!snapshot.areas.is_empty()).then_some(snapshot)
}
pub fn set_view(view:Option<Area>, ready_after_ns:u64) {
    let mut snapshot = STATE.lock().unwrap_or_else(|e|e.into_inner());
    snapshot.view = view;
    snapshot.ready_after_ns = ready_after_ns;
}
pub fn replace(areas: Vec<Area>){let areas:Arc<[Area]>=areas.into();let mut state=STATE.lock().unwrap_or_else(|e|e.into_inner());state.areas=areas;
    ACTIVE.store(!state.areas.is_empty(),std::sync::atomic::Ordering::Release);}

// Outward rounding in integer arithmetic. Width and height differ on a resized mirror/Retina.
// i64 subtraction cannot wrap with negative monitors; u64 products fit for u32 dimensions.
pub fn scissor(area:Area,view:Area,w:u32,h:u32)->Option<(i32,i32,i32,i32)> {
    fn axis(p:i32,n:u32,v:i32,len:u32,out:u32)->Option<(i32,i32)>{
        if len==0 || out==0 || out>i32::MAX as u32{return None;}
        let d=i64::from(p)-i64::from(v);
        let a=d.clamp(0,i64::from(len)) as u64;
        let b=(d+i64::from(n)).clamp(0,i64::from(len)) as u64;
        if b<=a {return None;}
        let lo=a*u64::from(out)/u64::from(len);
        let hi=(b*u64::from(out)).div_ceil(u64::from(len));
        Some((lo as i32,(hi-lo) as i32))
    }
    let(x,cx)=axis(area.x,area.w,view.x,view.w,w)?;
    let(y,cy)=axis(area.y,area.h,view.y,view.h,h)?;
    Some((x,y,cx,cy))
}
#[cfg(test)]
mod tests{
use super::*;
fn a(x:i32,y:i32,w:u32,h:u32)->Area{Area{x,y,w,h}}
#[test] fn negative_monitor_and_scaled_mirror(){assert_eq!(scissor(a(-150,50,50,20),a(-200,0,200,100),400,200),Some((100,100,100,40)))}
#[test] fn intersect_all_sides_and_exact_edge(){let v=a(100,50,100,100);assert_eq!(scissor(a(80,30,40,40),v,100,100),Some((0,0,20,20)));assert_eq!(scissor(a(190,140,20,40),v,100,100),Some((90,90,10,10)));assert_eq!(scissor(a(200,150,20,20),v,100,100),None);}
#[test] fn fractional_pixels_are_included(){assert_eq!(scissor(a(1,1,1,1),a(0,0,3,3),4,4),Some((1,1,2,2)))}
#[test] fn empty_and_extreme_coords_do_not_panic(){assert_eq!(scissor(a(i32::MIN,0,u32::MAX,5),a(i32::MAX-2,0,10,10),10,10),Some((0,0,2,5)));assert_eq!(scissor(a(0,0,2,0),a(0,0,4,4),8,8),None);}
}
