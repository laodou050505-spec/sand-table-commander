// swift Tools/skirmish_inlay.swift — original 1024px atlas for SkirmishInlay.cs.
// Pixel coordinates measured from the top left. Discs, sockets, walnut, plaques.
import AppKit
let space = CGColorSpace(name: CGColorSpace.sRGB)!
let c = CGContext(data:nil,width:1024,height:1024,bitsPerComponent:8,bytesPerRow:4096,
                  space:space,bitmapInfo:CGImageAlphaInfo.premultipliedLast.rawValue)!
c.translateBy(x:0,y:1024); c.scaleBy(x:1,y:-1)
typealias F = CGFloat
let gold = 0xc89953, light = 0xf5d597, pale = 0xfff1c9, bronze = 0x83562e, ink = 0x16111a
func color(_ rgb:Int) -> CGColor {
    CGColor(colorSpace:space,components:[F(rgb >> 16)/255,F(rgb >> 8 & 255)/255,F(rgb & 255)/255,1])!
}
func local(_ x:F, _ y:F, _ draw:()->Void) {
    c.saveGState(); c.translateBy(x:x,y:y); draw(); c.restoreGState()
}
func finish(_ fill:Int, _ edge:Int = 0, _ width:F = 0) {
    c.setFillColor(color(fill)); c.setStrokeColor(color(edge)); c.setLineWidth(width)
    c.drawPath(using:width > 0 ? .fillStroke : .fill)
}
func shape(_ coords:[F], _ fill:Int, _ edge:Int = 0, _ width:F = 0) {
    for i in stride(from:0,to:coords.count,by:2) {
        let p = CGPoint(x:coords[i],y:coords[i+1])
        if i==0 { c.move(to:p) } else { c.addLine(to:p) }
    }
    c.closePath(); finish(fill,edge,width)
}
func disc(_ r:F, _ fill:Int, _ edge:Int = 0, _ width:F = 0) {
    c.addEllipse(in:CGRect(x:-r,y:-r,width:r*2,height:r*2)); finish(fill,edge,width)
}
func diamond(_ x:F, _ y:F, _ w:F, _ h:F, _ fill:Int) {
    shape([x-w,y,x,y-h,x+w,y,x,y+h],fill)
}
func rays(_ count:Int,_ f:(Int)->Void) {
    local(0,0) {
        for i in 0..<count { f(i); c.rotate(by:2 * .pi / F(count)) }
    }
}
func gild(_ r:F) {
    disc(r,bronze,ink,4)
    disc(r-4,gold,light,3)
    disc(r-11,ink,bronze,4)
}
func ring() {
    gild(246); disc(229,0x2c1f1c,gold,2)
    rays(64) { i in
        if i%8 == 0 { diamond(0,-211,12,16,gold); diamond(0,-211,6,9,ink) }
        else { diamond(0,-211,4,i%4==0 ? 13:8,i%2==0 ? gold:bronze) }
    }
    gild(193)
}
func sword() {
    shape([-9,94,-9,174,9,174,9,94],bronze,ink,7)
    for i in 0..<4 { local(0,F(i)*12+114) { shape([-10,0,10,-3,10,3,-10,6],gold) } }
    local(0,167) { disc(15,gold,ink,5);disc(7,bronze) }
    shape([-18,100,-18,-122,0,-174,18,-122,18,100],pale,ink,8)
    shape([0,-158,14,-120,14,96,0,96],0xb7a17a)
    shape([-60,115,-55,88,-21,87,0,71,21,87,55,88,60,115,43,103,-43,103],gold,ink,5)
    diamond(0,95,12,14,light)
}
local(256,256) {
    ring()
    c.saveGState(); c.addEllipse(in:CGRect(x:-181,y:-181,width:362,height:362)); c.clip()
    for side:F in [-1,1] {
        local(0,0) {
            c.scaleBy(x:side,y:1)
            shape([0,-185,185,-185,185,185,0,185],side<0 ? 0x173767:0x801e25)
            for i in 0..<12 {
                local(0,0) {
                    c.rotate(by:F(i) * .pi/12)
                    shape([0,0,0,-188,23,-188],side<0 ? 0x224675:0x902f2c)
                }
            }
        }
    }
    c.restoreGState()
    diamond(0,-123,17,37,light)
    for a:F in [-1,1] { local(0,0) { c.rotate(by:a * .pi/4); sword() } }
    disc(44,ink,gold,6); disc(34,bronze,light,3)
}
local(768,256) {
    ring(); disc(181,0x162e34)
    rays(40) { _ in shape([0,-175,11,-175,0,0],0x203e42) }
    // Laurel branches with chased leaves.
    for side:F in [-1,1] {
        local(0,0) {
            c.scaleBy(x:side,y:1)
            for i in 0..<8 {
                local(0,0) {
                    c.rotate(by:F(i)*0.192+0.15)
                    shape([0,156,34,152,50,134,34,144],gold)
                    shape([13,154,32,164,55,154,31,155],gold)
                }
            }
        }
    }
    // Plumed, closed tournament helm, facing right.
    shape([43,-83,21,-126,-22,-149,-75,-139,-114,-108,-124,-73,-94,-94,-101,-73,-61,-94,-29,-98,4,-79],0x943628,ink,5)
    shape([32,-93,-5,-128,-53,-132,-99,-105,-50,-121,-2,-114],gold)
    shape([-57,4,-70,-34,-45,-71,6,-91,53,-74,73,-40,60,-2,36,49,56,90,-78,77,-46,44],gold,ink,7)
    shape([-58,-30,-37,-63,5,-80,37,-71,-9,-58,-34,-23],light)
    shape([-25,-17,65,-42,91,-16,76,49,48,68,-27,1],pale,ink,7)
    shape([-9,-12,78,-29,84,-15,13,-4],ink)
    for i in 0..<4 { local(F(i)*10+39,1) { shape([0,0,5,-1,2,F(i)*5+18,-3,F(i)*5+16],bronze) } }
    local(-30,-8) { disc(17,gold,ink,5);disc(7,bronze) }
    shape([-40,14,27,69,-46,56],bronze)
    diamond(0,141,14,22,light)
}
var rng:UInt64 = 395
func random() -> F {
    rng = rng &* 6364136223846793005 &+ 1
    return F(rng >> 32)/4294967296.0
}
// Walnut end rails, with a clean strip of polished brass below.
c.setFillColor(color(0x45261b)); c.fill(CGRect(x:0,y:512,width:1024,height:256))
local(0,512) {
    c.clip(to:CGRect(x:0,y:0,width:1024,height:256))
    for _ in 0..<1100 {
        let y = random()*275-12, x = random()*1400-500
        c.move(to:CGPoint(x:x,y:y))
        c.addCurve(to:CGPoint(x:x+530,y:y+2),control1:CGPoint(x:x+120,y:y+random()*16),control2:CGPoint(x:x+288,y:y-15))
        c.setLineWidth(random()*3); c.setStrokeColor(color(random()>0.5 ? 0xaa6134:0x1b1011))
        c.setAlpha(random()*0.35); c.strokePath()
    }
}
for i in 0...1 {
    local(F(i)*256+128,640) {
        let base = i == 0 ? 0x193a6c:0x78212b
        let rim = i == 0 ? 0x4373a3:0xac4132
        for x:F in [-1,1] { for y:F in [-1,1] {
            local(106*x,106*y) { disc(7,bronze,ink,2); disc(3,light) }
        }}
        disc(110,ink,bronze,3); disc(104,base,gold,3); disc(91,0x19191d,rim,4)
        rays(8) { _ in diamond(0,-98,7,5,gold) }
    }
}
for (i,col) in [gold,bronze,ink,light].enumerated() {
    c.setFillColor(color(col)); c.fill(CGRect(x:512+i*128,y:708,width:128,height:60))
}
// Navy enamel and warm illuminated state. Leave the centre free for live text.
for i in 0...1 {
    local(256+F(i)*512,896) {
        func plate(_ inset:F,_ col:Int) {
            let x=248-inset, y=90-inset, k:F=28
            shape([-x+k,-y,x-k,-y,x,-y+k,x,y-k,x-k,y,-x+k,y,-x,y-k,-x,-y+k],col)
        }
        plate(0,ink); plate(5,bronze); plate(8,light); plate(12,gold); plate(16,ink)
        plate(19,i==0 ? 0x12232c:0xc58e49); plate(22,i==0 ? 0x1b323b:0xfada91)
        for s:F in [-1,1] {
            local(0,0) {
                c.scaleBy(x:s,y:1)
                diamond(215,0,11,24,i==0 ? gold:bronze)
                for d:F in [-1,1] { local(0,0) {
                    c.scaleBy(x:1,y:d)
                    shape([213,33,212,45,196,61,115,61,191,55],i==0 ? gold:bronze)
                }}
            }
        }
    }
}
// Subtle metal patina and raking light. Source-atop preserves the cutout edges.
local(0,0) {
    c.setBlendMode(.sourceAtop)
    let shade = CGGradient(colorsSpace:space,colors:[color(0xffe6bf),color(0x201110),color(0x100a06)] as CFArray,locations:[0,0.43,1])!
    c.setAlpha(0.16)
    for x in [0,512] {
        local(F(x),0) {
            c.clip(to:CGRect(x:0,y:0,width:512,height:512))
            c.drawLinearGradient(shade,start:CGPoint(x:50,y:0),end:CGPoint(x:430,y:512),options:[.drawsBeforeStartLocation,.drawsAfterEndLocation])
        }
    }
    for _ in 0..<118000 {
        let x=random()*1024, y=random()*1024
        c.setAlpha(random()*0.22)
        c.setFillColor(color(random()<0.8 ? 0x1c110a:0xffdaa2))
        c.fillEllipse(in:CGRect(x:x,y:y,width:random()*4,height:random()*2.2))
    }
}
// Nine-slice mask for the tactical strip.
c.clear(CGRect(x:887,y:520,width:130,height:150))
local(952,596) {
    shape([-40,-56,40,-56,56,-40,56,40,40,56,-40,56,-56,40,-56,-40],0xffffff)
}
let tex = NSBitmapImageRep(cgImage:c.makeImage()!)
try tex.representation(using:.png,properties:[:])!.write(to:URL(fileURLWithPath:"Assets/_WarTable/Resources/SkirmishInlay.png"))
