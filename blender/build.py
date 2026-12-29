# 누구구구 복셀 월드 생성기
# 실행: Blender -b -P blender/build.py -- [--render]
# 만드는 것: 옥상(10cm 복셀), 주변 도시(1~4m 복셀), 산, 비둘기 부품(2.5cm 복셀)
# 결과: assets/world.blend, unity/Assets/Resources/Vox/*.bytes + 팔레트 PNG, public/map-data.js
import bpy, numpy as np, math, os, sys, json, random

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import voxlib
from voxlib import Palette, Grid, grid_quads, make_obj, palette_material, export_mesh, save_png, rng

ROOT = os.path.dirname(HERE)
VOX_DIR = os.path.join(ROOT, 'unity', 'Assets', 'Resources', 'Vox')
ASSETS = os.path.join(ROOT, 'assets')
os.makedirs(VOX_DIR, exist_ok=True)
os.makedirs(ASSETS, exist_ok=True)
RENDER = '--render' in sys.argv
random.seed(11)

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene

# ------------------------------------------------------------------ 팔레트
P = Palette()
for name, rgb, *rest in [
    ('concrete', (178, 174, 165)), ('concrete_dark', (138, 135, 128)), ('paver', (168, 165, 157), 3, 0.05), ('joint', (122, 120, 115), 1),
    ('urethane', (72, 128, 98), 3, 0.05), ('urethane_dark', (56, 104, 82)), ('yellow', (240, 194, 40), 2, 0.03), ('white', (238, 238, 232), 2, 0.03),
    ('steel', (152, 158, 164)), ('steel_dark', (92, 98, 104)), ('stainless', (204, 209, 214), 2, 0.04), ('ivory', (228, 224, 210), 2, 0.03),
    ('louver', (104, 110, 116), 2, 0.1), ('tank', (198, 208, 214), 2, 0.03), ('tank_seam', (150, 164, 174), 1), ('wood', (156, 108, 68), 3, 0.09),
    ('wood_dark', (112, 76, 48), 2), ('soil', (86, 64, 46)), ('leaf', (76, 128, 62), 3, 0.14), ('leaf_dark', (46, 92, 50), 3, 0.12),
    ('pine', (40, 82, 54), 3, 0.14), ('trunk', (98, 72, 52), 2), ('azalea', (216, 92, 142), 2, 0.1), ('grass', (100, 152, 72), 3, 0.08),
    ('solar', (30, 46, 88), 2, 0.1), ('solar_line', (132, 150, 190), 1), ('bmu', (236, 168, 30), 2, 0.04), ('red', (198, 52, 42), 2, 0.05),
    ('lamp', (255, 70, 50), 1), ('glass', (98, 152, 182), 3, 0.1), ('glass_teal', (84, 158, 160), 3, 0.1), ('glass_navy', (58, 92, 136), 3, 0.1),
    ('spandrel', (48, 66, 86), 2, 0.08), ('black', (32, 34, 38), 2, 0.1), ('door', (58, 92, 134), 2), ('pipe', (192, 196, 200), 2, 0.04),
    ('cone', (240, 112, 32), 1), ('styro', (236, 236, 228), 1), ('blue_plastic', (40, 100, 190), 1), ('lettuce', (130, 190, 80), 2, 0.1),
    ('apt', (228, 222, 208), 3, 0.03), ('apt_warm', (212, 196, 172), 3, 0.03), ('accent_brown', (150, 92, 70), 1), ('accent_blue', (72, 104, 146), 1),
    ('accent_green', (86, 132, 110), 1), ('window', (66, 86, 108), 2, 0.1), ('window_lit', (255, 216, 136), 1), ('office', (168, 166, 160), 3, 0.05),
    ('office_dark', (104, 108, 114), 3, 0.05), ('brick', (164, 84, 62), 3, 0.06), ('stucco', (206, 200, 190), 3, 0.04), ('roof_green', (62, 124, 92), 2, 0.05),
    ('roof_grey', (120, 122, 124), 2, 0.05), ('tank_yellow', (240, 202, 62), 1), ('tank_blue', (62, 122, 192), 1), ('asphalt', (62, 64, 70), 2, 0.05),
    ('lane', (230, 230, 220), 1), ('sidewalk', (172, 170, 162), 2, 0.03), ('lot', (150, 148, 142), 2, 0.04), ('tree', (64, 124, 62), 3, 0.14),
    ('ginkgo', (226, 190, 60), 2, 0.08), ('river', (74, 124, 152), 3, 0.05), ('park', (110, 160, 84), 3, 0.06), ('dirt', (190, 160, 118), 2, 0.04),
    ('mountain', (72, 112, 72), 3, 0.1), ('mountain_dark', (52, 86, 62), 3, 0.1), ('rock', (152, 147, 137), 3, 0.06), ('car_white', (236, 236, 236), 1),
    ('car_black', (40, 40, 44), 1), ('car_silver', (170, 174, 180), 1), ('taxi', (236, 152, 62), 1), ('bus_blue', (40, 92, 192), 1), ('bus_green', (52, 152, 82), 1),
    ('neon', (255, 60, 60), 1),
]:
    P.add(name, rgb, *(rest if rest else ()))
pal_img = P.image('palette')
save_png(pal_img, os.path.join(VOX_DIR, 'palette.png'))
MAT = palette_material('VoxelWorld', pal_img)

OBST = []   # 충돌 상자: 게임 좌표 (x, z 중심, w, d, 높이)


def obst(kind, x0, x1, y0, y1, h):
    OBST.append({'type': kind, 'x': round((x0 + x1) / 2, 2), 'z': round((y0 + y1) / 2, 2), 'w': round(x1 - x0, 2), 'd': round(y1 - y0, 2), 'h': round(h, 2)})


# ------------------------------------------------------------------ 옥상 (10cm 복셀)
def build_roof():
    g = Grid(P, (-21, -21, -0.6), (21, 21, 10.6), 0.1)
    B = g.box
    H = 20.0
    B(-20.6, 20.6, -20.6, 20.6, -0.6, -0.1, 'concrete_dark', False)

    # 바닥: 60cm 콘크리트 판석. 판석마다 명암이 조금씩 다르다.
    s = g.sl(-H, H, -H, H, -0.1, 0)
    X, Y, _ = g.coords(s)
    ix, iy = np.floor(X / 0.1 + 0.5).astype(int), np.floor(Y / 0.1 + 0.5).astype(int)
    tile = ((ix // 6) * 7349 + (iy // 6) * 9151) % 3
    fl = (P.names['paver'][0] + tile).astype(np.uint8)
    fl[(ix % 6 == 0) | (iy % 6 == 0)] = P.idx('joint')
    stain = rng.random(fl.shape) < 0.012
    fl[stain] = P.idx('concrete_dark', 0)
    g.a[s] = fl

    def floor(x0, x1, y0, y1, fn, mat, noise=True):
        g.where(x0, x1, y0, y1, -0.1, 0, fn, mat, noise)

    every = lambda X, Y, Z: np.ones(X.shape, bool)
    # 설비 구역: 초록 우레탄 방수
    floor(-H, H, -H, -6.5, every, 'urethane')
    floor(7.5, H, -6.5, 0, every, 'urethane')
    floor(-H, -11, -6.5, 1.5, every, 'urethane')
    floor(-H, H, -6.6, -6.4, lambda X, Y, Z: (X < 7.5) & (X > -11), 'yellow', False)

    # 중앙 설비 구역 (실외기 단지, 공조기, 태양광) 바닥
    floor(0.8, 13.2, 2.6, 8.2, every, 'urethane')
    floor(0.8, 13.2, 9.6, 19.0, every, 'urethane')

    # 난간: 콘크리트 파라펫 + 스테인리스 핸드레일, 모서리 항공장애등
    for x0, x1, y0, y1 in [(-20.3, 20.3, 19.7, 20.3), (-20.3, 20.3, -20.3, -19.7), (19.7, 20.3, -20.3, 20.3), (-20.3, -19.7, -20.3, 20.3)]:
        B(x0, x1, y0, y1, -0.1, 1.1, 'concrete')
        B(x0, x1, y0, y1, 1.1, 1.2, 'concrete_dark', False)
        horiz = (x1 - x0) > 1
        for t in np.arange(-20, 20.01, 2.0):
            px, py = (t, (y0 + y1) / 2) if horiz else ((x0 + x1) / 2, t)
            B(px - 0.05, px + 0.05, py - 0.05, py + 0.05, 1.2, 1.6, 'stainless', False)
        if horiz:
            B(x0, x1, (y0 + y1) / 2 - 0.05, (y0 + y1) / 2 + 0.05, 1.6, 1.7, 'stainless', False)
            B(x0, x1, (y0 + y1) / 2 - 0.05, (y0 + y1) / 2 + 0.05, 1.35, 1.4, 'stainless', False)
        else:
            B((x0 + x1) / 2 - 0.05, (x0 + x1) / 2 + 0.05, y0, y1, 1.6, 1.7, 'stainless', False)
            B((x0 + x1) / 2 - 0.05, (x0 + x1) / 2 + 0.05, y0, y1, 1.35, 1.4, 'stainless', False)
    for cx in (-20, 20):
        for cy in (-20, 20):
            B(cx - 0.15, cx + 0.15, cy - 0.15, cy + 0.15, 1.2, 1.9, 'steel_dark', False)
            B(cx - 0.2, cx + 0.2, cy - 0.2, cy + 0.2, 1.9, 2.2, 'lamp', False)
    # 배수구
    for dx, dy in [(-18.5, -18.5), (18.5, 18.5), (-18.5, 18.6), (18.5, -18.5), (0, 19.2)]:
        floor(dx - 0.3, dx + 0.3, dy - 0.3, dy + 0.3, lambda X, Y, Z: ((X // 0.1) % 2 == 0), 'steel_dark', False)

    def louvers(x0, x1, y0, y1, z0, z1):
        g.where(x0, x1, y0, y1, z0, z1, lambda X, Y, Z: (np.floor(Z / 0.1 + 0.5) % 2 == 0), 'louver', 0)
        g.where(x0, x1, y0, y1, z0, z1, lambda X, Y, Z: (np.floor(Z / 0.1 + 0.5) % 2 == 1), 'black', False)

    # 1) 옥탑 (엘리베이터 기계실 + 계단실)
    x0, x1, y0, y1, h = -6, 4, -16, -8, 4.2
    B(x0, x1, y0, y1, 0, h, 'concrete')
    B(x0 - 0.2, x1 + 0.2, y0 - 0.2, y1 + 0.2, h, h + 0.3, 'concrete_dark')
    g.where(x0, x1, y0, y1, 0, h, lambda X, Y, Z: (np.abs(Z - 2.1) < 0.06), 'concrete_dark', False)   # 줄눈
    B(-1.6, -0.4, y1, y1 + 0.1, 0, 2.2, 'door')           # 철문
    B(-0.65, -0.5, y1 + 0.1, y1 + 0.2, 1.0, 1.15, 'stainless', False)
    B(-1.8, -0.2, y1, y1 + 0.9, 2.35, 2.45, 'concrete_dark', False)   # 캐노피
    B(-1.9, -0.1, y1, y1 + 1.0, -0.0, 0.1, 'concrete_dark', False)   # 문턱
    louvers(1.0, 3.2, y1, y1 + 0.1, 0.6, 2.6)
    louvers(x0 - 0.1, x0, -14.5, -10.5, 1.0, 3.4)
    louvers(x1, x1 + 0.1, -14.5, -11.5, 1.0, 3.4)
    B(-3.6, -2.4, y1, y1 + 0.1, 1.2, 2.0, 'black')          # 창
    B(-3.7, -2.3, y1, y1 + 0.15, 1.1, 1.2, 'stainless', False)
    B(-5.2, -5.0, y1, y1 + 0.15, 0, 4.2, 'pipe', False)     # 우수관
    B(x1, x1 + 0.4, -9.2, -8.6, 0, 3.2, 'steel')             # 사다리
    for z in np.arange(0.3, 4.2, 0.3):
        B(x1, x1 + 0.1, -9.2, -8.6, z, z + 0.1, 'steel_dark', False)
    obst('penthouse', x0, x1, y0, y1 + 0.1, h + 0.3)
    # 옥탑 위: 안테나, 위성 접시, 피뢰침, 실외 팬
    B(-4.2, -4.0, -14.2, -14.0, h + 0.3, 10.2, 'steel')
    for z in (6.2, 7.4, 8.6):
        B(-4.9, -3.3, -14.15, -14.05, z, z + 0.1, 'steel_dark', False)
        B(-4.15, -4.05, -14.8, -13.4, z + 0.4, z + 0.5, 'steel_dark', False)
    B(-4.25, -3.95, -14.25, -13.95, 10.2, 10.5, 'lamp', False)
    for dx, dy in ((1.5, -12), (2.8, -14)):
        g.where(dx - 0.8, dx + 0.8, dy - 0.8, dy + 0.8, h + 0.6, h + 1.6,
                lambda X, Y, Z, dx=dx, dy=dy: np.abs(np.hypot(X - dx, Y - dy) - (Z - h - 0.6) * 0.75) < 0.09, 'white')
        B(dx - 0.05, dx + 0.05, dy - 0.05, dy + 0.05, h + 0.3, h + 1.2, 'steel_dark', False)
    for dx in (-1.5, 0):
        g.cyl(dx, -10.5, 0.45, h + 0.3, h + 0.7, 'steel')
        g.cyl(dx, -10.5, 0.3, h + 0.7, h + 0.8, 'black', False)
    B(3.4, 3.5, -8.5, -8.4, h + 0.3, h + 2.6, 'stainless', False)

    # 2) 냉각탑 두 기
    for cx in (10.5, 15.5):
        cy, w = -14.0, 1.8
        B(cx - w, cx + w, cy - w, cy + w, 0, 0.4, 'steel_dark')
        B(cx - w, cx + w, cy - w, cy + w, 0.4, 3.2, 'ivory')
        louvers(cx - w - 0.1, cx + w + 0.1, cy - w + 0.3, cy + w - 0.3, 0.6, 1.8)
        louvers(cx - w + 0.3, cx + w - 0.3, cy - w - 0.1, cy + w + 0.1, 0.6, 1.8)
        B(cx - w, cx + w, cy - w, cy + w, 3.2, 3.3, 'steel', False)
        g.cyl(cx, cy, 1.3, 3.3, 3.9, 'ivory', True, inner=1.1)
        g.where(cx - 1.2, cx + 1.2, cy - 1.2, cy + 1.2, 3.5, 3.6,
                lambda X, Y, Z, cx=cx, cy=cy: (np.hypot(X - cx, Y - cy) < 1.15) & ((np.abs(X - cx) < 0.12) | (np.abs(Y - cy) < 0.12) | (np.hypot(X - cx, Y - cy) < 0.3)), 'steel_dark', False)
        B(cx + w, cx + w + 0.1, cy - 0.3, cy + 0.3, 0.4, 3.2, 'steel')
        obst('cooling', cx - w - 0.1, cx + w + 0.1, cy - w - 0.1, cy + w + 0.1, 3.9)
    # 냉각수 배관 (받침대 위 은색 보온 배관)
    for py, pz in ((-10.6, 0.45), (-10.2, 0.45), (-9.8, 0.75)):
        B(6.8, 17.3, py - 0.15, py + 0.15, pz - 0.15, pz + 0.15, 'pipe')
    for px in np.arange(7.2, 17.3, 2.0):
        B(px - 0.1, px + 0.1, -10.9, -9.5, 0, 0.3, 'concrete_dark', False)
        B(px + 0.9, px + 1.0, -10.8, -9.6, 0.25, 0.95, 'steel_dark', False)   # 플랜지
    for px, py in ((10.5, -11.2), (15.5, -11.2)):
        B(px - 0.15, px + 0.15, py - 1.0, py + 0.6, 0.3, 0.6, 'pipe')
    obst('pipes', 6.7, 17.4, -10.9, -9.5, 0.95)

    # 3) 패널 물탱크
    x0, x1, y0, y1 = -17.5, -12.5, -17.5, -12.5
    for bx in np.arange(x0 + 0.2, x1, 1.5):
        B(bx, bx + 0.3, y0, y1, 0, 0.5, 'concrete_dark')
    B(x0, x1, y0, y1, 0.5, 3.5, 'tank')
    s = g.sl(x0 - 0.1, x1 + 0.1, y0 - 0.1, y1 + 0.1, 0.5, 3.5)
    Xc, Yc, Zc = g.coords(s)
    seam = (np.abs(((Xc - x0) % 1.0) - 0.5) > 0.44) | (np.abs(((Yc - y0) % 1.0) - 0.5) > 0.44) | (np.abs(((Zc - 0.5) % 1.0) - 0.5) > 0.44)
    reg = g.a[s]
    reg[seam & (reg != 0)] = P.idx('tank_seam')
    cross = (np.abs(((Xc - x0) % 1.0) - ((Zc - 0.5) % 1.0)) < 0.06) | (np.abs(((Xc - x0) % 1.0) + ((Zc - 0.5) % 1.0) - 1.0) < 0.06)
    cross2 = (np.abs(((Yc - y0) % 1.0) - ((Zc - 0.5) % 1.0)) < 0.06) | (np.abs(((Yc - y0) % 1.0) + ((Zc - 0.5) % 1.0) - 1.0) < 0.06)
    reg[(cross | cross2) & (reg != 0) & ~seam] = P.idx('tank', 0)
    B(-15.4, -14.6, -15.4, -14.6, 3.5, 3.65, 'steel_dark', False)   # 맨홀
    B(x1, x1 + 0.1, -15.3, -14.7, 0, 3.5, 'steel')
    for z in np.arange(0.3, 3.5, 0.3):
        B(x1, x1 + 0.15, -15.3, -14.7, z, z + 0.1, 'steel_dark', False)
    B(x1, x1 + 0.3, -13.3, -13.0, 0.2, 0.5, 'pipe')
    B(x1 + 0.3, x1 + 0.6, -13.3, -13.0, 0, 0.5, 'pipe')
    obst('tank', x0, x1 + 0.15, y0, y1, 3.65)

    # 4) 시스템 에어컨 실외기
    def ac_unit(ux, row_y):
        ax0, ax1, ay0, ay1 = ux - 0.5, ux + 0.5, row_y - 0.4, row_y + 0.4
        B(ax0 - 0.05, ax1 + 0.05, ay0, ay0 + 0.15, 0, 0.15, 'concrete_dark', False)
        B(ax0 - 0.05, ax1 + 0.05, ay1 - 0.15, ay1, 0, 0.15, 'concrete_dark', False)
        B(ax0, ax1, ay0, ay1, 0.15, 1.75, 'ivory')
        louvers(ax0 + 0.1, ax1 - 0.1, ay1, ay1 + 0.1, 0.3, 1.3)
        g.cyl(ux, row_y, 0.38, 1.75, 1.85, 'black', False)
        g.cyl(ux, row_y, 0.42, 1.75, 1.9, 'steel_dark', False, inner=0.36)
        B(ax0, ax0 + 0.2, ay0 - 0.1, ay0, 0.2, 0.5, 'black', False)
        obst('ac', ax0, ax1, ay0, ay1 + 0.1, 1.9)

    for row_y in (-3.4, -0.6):
        for ux in (-17.4, -15.6, -13.8, -12.0):
            ac_unit(ux, row_y)
        B(-18.2, -11.4, row_y - 0.65, row_y - 0.5, 0.1, 0.25, 'pipe', False)   # 냉매 배관 덕트
    for row_y in (3.6, 6.4):                 # 중앙 실외기 단지
        for ux in (2.0, 3.9, 5.8, 7.7, 9.6, 11.5):
            ac_unit(ux, row_y)
        B(1.2, 12.3, row_y - 0.65, row_y - 0.5, 0.1, 0.25, 'pipe', False)
    for ux in (-6.6, -4.7):                  # 정원 옆 소형 단지
        ac_unit(ux, 3.6)

    # 4-1) 대형 공조기(AHU) 두 대와 덕트
    for x0 in (1.4, 7.6):
        x1, y0, y1 = x0 + 4.6, 10.4, 12.4
        B(x0, x1, y0, y1, 0, 0.2, 'steel_dark')
        B(x0, x1, y0, y1, 0.2, 2.2, 'ivory')
        louvers(x0 + 0.3, x0 + 1.8, y1, y1 + 0.1, 0.6, 1.8)
        louvers(x0 + 2.6, x1 - 0.3, y0 - 0.1, y0, 0.6, 1.8)
        g.where(x0, x1, y0, y1, 0.2, 2.2, lambda X, Y, Z, x0=x0: np.abs(((X - x0) % 1.5) - 0.75) > 0.7, 'steel', False)
        B(x0 + 0.4, x0 + 1.6, y0 + 0.4, y1 - 0.4, 2.2, 2.7, 'stainless')      # 상부 덕트
        B(x0 + 1.6, x1 - 0.2, y0 + 0.6, y1 - 0.6, 2.3, 2.6, 'stainless')
        obst('ahu', x0, x1, y0 - 0.1, y1 + 0.1, 2.7)

    # 5) 태양광 패널
    def solar_row(x0, x1, ry):
        for px in np.arange(x0 + 0.3, x1, 2.2):
            B(px, px + 0.1, ry + 0.75, ry + 0.85, 0, 1.0, 'steel', False)
            B(px, px + 0.1, ry + 0.1, ry + 0.2, 0, 0.45, 'steel', False)
        g.where(x0, x1, ry, ry + 1.0, 0.3, 1.3, lambda X, Y, Z: np.abs(Z - (0.45 + (Y - ry) * 0.62)) < 0.07, 'solar')
        g.where(x0, x1, ry, ry + 1.0, 0.3, 1.3,
                lambda X, Y, Z: (np.abs(Z - (0.45 + (Y - ry) * 0.62)) < 0.07) & ((((X - x0) % 1.0) < 0.1) | (np.abs(Y - ry - 0.5) < 0.05)), 'solar_line', False)
        obst('solar', x0, x1, ry, ry + 1.0, 1.15)

    for ry in (-5.2, -3.4, -1.6):
        solar_row(9.0, 18.5, ry)
    for ry in (14.0, 15.8, 17.6):
        solar_row(1.6, 6.6, ry)
        solar_row(7.6, 12.6, ry)

    # 6) 옥상정원: 목재 데크, 화단, 소나무, 벤치, 퍼걸러
    dx0, dx1, dy0, dy1 = -19.7, -7.5, 5.5, 19.7
    s = g.sl(dx0, dx1, dy0, dy1, -0.1, 0)
    X, Y, _ = g.coords(s)
    plank = np.floor(Y / 0.2).astype(int)
    seg = np.floor((X + (plank % 3) * 0.7) / 2.4).astype(int)
    g.a[s] = (P.names['wood'][0] + (plank * 31 + seg * 17) % 3).astype(np.uint8)
    reg = g.a[s]
    reg[(np.abs((Y / 0.2) % 1.0 - 0.5) > 0.45) & (rng.random(reg.shape) < 0.9)] = P.idx('wood_dark', 0)
    floor(-17.5, -12.5, 6.5, 10.5, lambda X, Y, Z: rng.random(X.shape) < 2, 'grass')   # 잔디

    def planter(x0, x1, y0, y1, h=0.6):
        B(x0, x1, y0, y1, 0, h, 'wood_dark')
        B(x0 + 0.1, x1 - 0.1, y0 + 0.1, y1 - 0.1, h - 0.1, h, 'soil')
        g.where(x0, x1, y0, y1, 0, h, lambda X, Y, Z: (np.abs(Z - 0.3) < 0.04), 'wood', False)
        obst('planter', x0, x1, y0, y1, h)

    def shrub(cx, cy, cz, r, mat='leaf'):
        g.ball(cx, cy, cz, r, r, r * 0.8, mat)
        g.where(cx - r, cx + r, cy - r, cy + r, cz - r, cz + r,
                lambda X, Y, Z: (((X - cx) / r) ** 2 + ((Y - cy) / r) ** 2 + ((Z - cz) / (r * 0.8)) ** 2 <= 1) & (rng.random(X.shape) < 0.25), 'leaf_dark')

    def pine(cx, cy, base, height):
        # 한국 소나무: 휘어진 줄기 위에 납작한 솔잎 뭉치가 층층이
        for k in range(int(height / 0.1)):
            z = base + k * 0.1
            ox = math.sin(k * 0.09) * 0.25
            B(cx + ox - 0.1, cx + ox + 0.1, cy - 0.1, cy + 0.1, z, z + 0.1, 'trunk')
        top = base + height
        for (ox, oy, oz, r) in [(0.2, 0, 0, 0.95), (-0.5, 0.3, -0.5, 0.7), (0.7, -0.3, -0.7, 0.6), (-0.1, -0.4, 0.4, 0.6)]:
            g.ball(cx + ox, cy + oy, top + oz, r, r, r * 0.45, 'pine')

    planter(-19.6, -18.4, 6.0, 19.0)
    for py, hgt in ((8.0, 2.6), (12.5, 3.2), (17.0, 2.4)):
        pine(-19.0, py, 0.5, hgt)
    for py in (10.2, 14.8):
        shrub(-19.0, py, 0.85, 0.5)
    planter(-17.6, -8.6, 18.4, 19.6)
    for i, px in enumerate(np.arange(-17.0, -8.8, 1.05)):
        shrub(px, 19.0, 0.9, 0.48, 'azalea' if i % 3 == 1 else 'leaf')
    for by in (12.2, 15.4):          # 벤치
        B(-14.4, -12.4, by - 0.25, by + 0.25, 0.35, 0.45, 'wood')
        B(-14.3, -14.1, by - 0.2, by + 0.2, 0, 0.35, 'steel_dark', False)
        B(-12.7, -12.5, by - 0.2, by + 0.2, 0, 0.35, 'steel_dark', False)
        obst('bench', -14.4, -12.4, by - 0.25, by + 0.25, 0.45)
    for px in (-11.2, -8.4):         # 퍼걸러
        for py in (7.0, 10.2):
            B(px - 0.1, px + 0.1, py - 0.1, py + 0.1, 0, 2.6, 'wood_dark')
            obst('post', px - 0.12, px + 0.12, py - 0.12, py + 0.12, 2.6)
    for py in (7.0, 10.2):
        B(-11.6, -8.0, py - 0.08, py + 0.08, 2.6, 2.8, 'wood_dark')
    for px in np.arange(-11.5, -8.0, 0.4):
        B(px, px + 0.1, 6.6, 10.6, 2.8, 2.9, 'wood')
    B(-10.3, -9.3, 8.1, 9.1, 0.65, 0.72, 'wood')    # 테이블
    B(-9.85, -9.75, 8.55, 8.65, 0, 0.65, 'steel_dark', False)
    obst('table', -10.3, -9.3, 8.1, 9.1, 0.72)

    # 7) 곤돌라(BMU) 크레인과 레일
    for rx in (17.4, 18.8):
        B(rx - 0.05, rx + 0.05, 1.5, 19.0, 0, 0.1, 'steel_dark', False)
    for ty in np.arange(1.8, 19.0, 1.2):
        B(17.3, 18.9, ty, ty + 0.1, 0, 0.05, 'steel', False)
    bx0, bx1, by0, by1 = 17.1, 19.1, 13.4, 16.4
    B(bx0, bx1, by0, by1, 0.15, 0.4, 'steel_dark')
    B(bx0 + 0.1, bx1 - 0.1, by0 + 0.2, by1 - 0.2, 0.4, 2.0, 'bmu')
    louvers(bx0, bx0 + 0.1, by0 + 0.6, by1 - 0.6, 0.8, 1.6)
    g.cyl(18.1, 14.9, 0.5, 2.0, 2.4, 'steel_dark')
    g.where(17.6, 23, 14.6, 15.2, 2.3, 4.6, lambda X, Y, Z: np.abs(Z - (2.5 + (X - 18.1) * 0.42)) < 0.16, 'bmu')
    B(20.9, 21.0, 14.85, 14.95, 1.4, 4.0, 'black', False)
    g.where(bx0 + 0.1, bx1 - 0.1, by0 + 0.2, by0 + 0.3, 0.4, 0.7, lambda X, Y, Z: ((X + Z) // 0.2) % 2 == 0, 'black', False)
    obst('bmu', bx0, bx1, by0, by1, 2.4)

    # 8) 버섯형 환기구
    for vx, vy in ((-3, 0.5), (-9, 1.2), (3.5, -4), (-0.6, 17.5), (14.8, 8.6)):
        B(vx - 0.45, vx + 0.45, vy - 0.45, vy + 0.45, 0, 0.35, 'concrete')
        g.cyl(vx, vy, 0.3, 0.35, 0.85, 'stainless')
        g.where(vx - 0.6, vx + 0.6, vy - 0.6, vy + 0.6, 0.85, 1.15, lambda X, Y, Z, vx=vx, vy=vy: np.hypot(X - vx, Y - vy) < 0.58 - (Z - 0.85) * 1.2, 'stainless')
        obst('vent', vx - 0.45, vx + 0.45, vy - 0.45, vy + 0.45, 1.15)

    # 9) 풍향계 기둥, 소화기함, 생활 소품 (스티로폼 텃밭, 빨간 플라스틱 의자, 러버콘)
    B(15.4, 15.5, 16.4, 16.5, 0, 3.2, 'stainless', False)
    g.where(15.5, 16.6, 16.3, 16.6, 2.8, 3.2, lambda X, Y, Z: (np.abs(Y - 16.45) < 0.14 - (X - 15.5) * 0.06) & (np.abs(Z - 3.0) < 0.16 - (X - 15.5) * 0.07), 'cone')
    g.where(15.5, 16.6, 16.3, 16.6, 2.8, 3.2, lambda X, Y, Z: (np.abs(Y - 16.45) < 0.14 - (X - 15.5) * 0.06) & (np.abs(Z - 3.0) < 0.16 - (X - 15.5) * 0.07) & (((X - 15.5) // 0.2) % 2 == 1), 'white', False)
    obst('post', 15.3, 15.6, 16.3, 16.6, 3.2)
    B(4.1, 4.5, -13.6, -13.0, 0, 0.9, 'red')
    B(4.5, 4.52, -13.5, -13.1, 0.3, 0.7, 'white', False)
    obst('box', 4.0, 4.5, -13.6, -13.0, 0.9)
    for i, sx in enumerate((-5.6, -4.6)):
        B(sx, sx + 0.8, -7.7, -7.2, 0, 0.35, 'styro', False)
        B(sx + 0.05, sx + 0.75, -7.65, -7.25, 0.3, 0.35, 'soil')
        g.where(sx + 0.05, sx + 0.75, -7.65, -7.25, 0.35, 0.6, lambda X, Y, Z: rng.random(X.shape) < 0.5 - (Z - 0.35) * 1.6, 'lettuce')
    obst('box', -5.6, -3.8, -7.7, -7.2, 0.6)
    B(-2.9, -2.5, -7.6, -7.2, 0.3, 0.38, 'red', False)     # 빨간 플라스틱 의자
    for lx, ly in ((-2.9, -7.6), (-2.6, -7.6), (-2.9, -7.3), (-2.6, -7.3)):
        B(lx, lx + 0.1, ly, ly + 0.1, 0, 0.3, 'red', False)
    obst('box', -2.9, -2.5, -7.6, -7.2, 0.38)
    for cx, cy in ((14.6, 2.2), (-0.2, 9.0), (14.4, 12.2)):
        B(cx - 0.2, cx + 0.2, cy - 0.2, cy + 0.2, 0, 0.05, 'black', False)
        g.where(cx - 0.2, cx + 0.2, cy - 0.2, cy + 0.2, 0.05, 0.7, lambda X, Y, Z, cx=cx, cy=cy: np.maximum(np.abs(X - cx), np.abs(Y - cy)) < 0.17 - (Z - 0.05) * 0.2, 'cone', False)
        g.where(cx - 0.2, cx + 0.2, cy - 0.2, cy + 0.2, 0.3, 0.42, lambda X, Y, Z, cx=cx, cy=cy: np.maximum(np.abs(X - cx), np.abs(Y - cy)) < 0.17 - (Z - 0.05) * 0.2, 'white', False)
        obst('cone', cx - 0.2, cx + 0.2, cy - 0.2, cy + 0.2, 0.7)
    return g


# ------------------------------------------------------------------ 도시
CITY_P, CITY_C = [], []


def emit(g):
    p, c = grid_quads(g)
    CITY_P.append(p); CITY_C.append(c)


GROUND = -124.0
FONT = {'1': ['010', '110', '010', '010', '111'], '0': ['111', '101', '101', '101', '111'], '2': ['111', '001', '111', '100', '111'],
        '3': ['111', '001', '111', '001', '111'], '5': ['111', '100', '111', '001', '111'], '7': ['111', '001', '010', '010', '010']}


def tower_glass(cx, cy, w, d, h, vs, kind='glass', crown=True):
    g = Grid(P, (cx - w / 2, cy - d / 2, GROUND), (cx + w / 2, cy + d / 2, GROUND + h + 14), vs)
    sh = random.randrange(3)
    s = g.box(cx - w / 2, cx + w / 2, cy - d / 2, cy + d / 2, GROUND, GROUND + h, kind, sh)
    X, Y, Z = g.coords(s)
    k = np.floor((Z - GROUND) / vs + 0.5).astype(int)
    reg = g.a[s]
    fl = 4 if vs <= 1 else 2
    reg[k % fl == fl - 1] = P.idx('spandrel', sh)
    if vs <= 2:
        u = np.floor((X + Y) / vs + 0.5).astype(int)
        m = (u % 4 == 0) & (k % fl != fl - 1)
        reg[m] = P.idx(kind, sh + 1)
    reg[k < (6 / vs)] = P.idx('office_dark', sh)       # 저층 포디움
    top = GROUND + h
    g.box(cx - w / 2, cx + w / 2, cy - d / 2, cy + d / 2, top - vs, top, 'roof_grey', sh)
    if crown:
        g.box(cx - w * 0.3, cx + w * 0.3, cy - d * 0.3, cy + d * 0.3, top, top + max(vs, 5), 'office_dark', sh)
        g.box(cx - w * 0.3, cx - w * 0.3 + vs, cy - d * 0.3, cy - d * 0.3 + vs, top, top + 13, 'steel_dark', False)
    emit(g)


def tower_office(cx, cy, w, d, h, vs):
    g = Grid(P, (cx - w / 2, cy - d / 2, GROUND), (cx + w / 2, cy + d / 2, GROUND + h + 6), vs)
    sh = random.randrange(3)
    mat = random.choice(['office', 'office_dark', 'stucco'])
    s = g.box(cx - w / 2, cx + w / 2, cy - d / 2, cy + d / 2, GROUND, GROUND + h, mat, sh)
    X, Y, Z = g.coords(s)
    k = np.floor((Z - GROUND) / vs + 0.5).astype(int)
    reg = g.a[s]
    if vs <= 1:
        u = np.floor((X + Y) / vs + 0.5).astype(int)
        reg[(k % 4 >= 1) & (k % 4 <= 2) & (u % 5 != 0) & (k > 4)] = P.idx('window', sh)
    else:
        reg[(k % 2 == 1)] = P.idx('window', sh)
    top = GROUND + h
    g.box(cx - w / 2, cx + w / 2, cy - d / 2, cy + d / 2, top - vs, top, random.choice(['roof_green', 'roof_grey']), sh)
    g.box(cx - w / 2 + vs, cx - w / 2 + vs + max(vs, 5), cy - d / 2 + vs, cy - d / 2 + vs + max(vs, 4), top, top + max(vs, 3), 'office_dark', sh)
    emit(g)


def apartment(cx, cy, w, d, h, vs, number, accent):
    # 판상형 아파트: 남쪽은 발코니 띠, 측벽에는 동 번호
    g = Grid(P, (cx - w / 2, cy - d / 2, GROUND), (cx + w / 2, cy + d / 2, GROUND + h + 8), vs)
    wall = random.choice(['apt', 'apt_warm'])
    sh = random.randrange(3)
    s = g.box(cx - w / 2, cx + w / 2, cy - d / 2, cy + d / 2, GROUND, GROUND + h, wall, sh)
    X, Y, Z = g.coords(s)
    k = np.floor((Z - GROUND) / vs + 0.5).astype(int)
    u = np.floor((X - cx + w / 2) / vs).astype(int)
    reg = g.a[s]
    fl = 3 if vs <= 1 else (2 if vs <= 2 else 2)
    south = Y > cy + d / 2 - vs
    north = Y < cy - d / 2 + vs
    unit = max(2, int(round(9 / vs)))
    reg[south & (k % fl != 0) & (u % unit != 0)] = P.idx('window', sh)
    if vs <= 1:
        reg[north & (k % fl == 1) & (u % 3 == 1)] = P.idx('window', sh)
        lit = south & (k % fl == 1) & (u % unit != 0) & (rng.random(reg.shape) < 0.02)
        reg[lit] = P.idx('window_lit')
    else:
        reg[north & (k % fl == 1) & (u % 2 == 1)] = P.idx('window', sh)
    top = GROUND + h
    reg[(Z > top - 3 * max(1, vs)) & (south | north)] = P.idx(accent)
    # 측벽 동 번호
    if vs <= 2:
        px = max(1, int(round(2 / vs)))
        for side, xs in ((-1, slice(0, 1)), (1, slice(-1, None))):
            for ci, ch in enumerate(str(number)):
                for r, row in enumerate(FONT[ch]):
                    for c2, bit in enumerate(row):
                        if bit == '1':
                            yy = (1 + ci * 4 + c2) * px if side > 0 else reg.shape[1] - (1 + ci * 4 + c2 + 1) * px
                            zz = reg.shape[2] - int(8 / vs) - (6 + r + 1) * px
                            if 0 <= yy < reg.shape[1] - px + 1 and zz > 0:
                                reg[xs, yy:yy + px, zz:zz + px] = P.idx(accent)
    g.box(cx - w / 2, cx + w / 2, cy - d / 2, cy + d / 2, top - vs, top, 'roof_green', sh)
    for ox in (-w * 0.3, 0, w * 0.3):
        g.box(cx + ox - 3, cx + ox + 3, cy - 3, cy + 3, top, top + 4, wall, sh)
        g.box(cx + ox - 4, cx + ox + 4, cy - 4, cy + 4, top + 4, top + 4 + max(vs, 1), accent, False)
    emit(g)


def villa(cx, cy, w, d, h, vs=1.0):
    g = Grid(P, (cx - w / 2, cy - d / 2, GROUND), (cx + w / 2, cy + d / 2, GROUND + h + 4), vs)
    mat = random.choice(['brick', 'brick', 'stucco', 'apt_warm'])
    sh = random.randrange(3)
    s = g.box(cx - w / 2, cx + w / 2, cy - d / 2, cy + d / 2, GROUND, GROUND + h, mat, sh)
    X, Y, Z = g.coords(s)
    k = np.floor((Z - GROUND) / vs + 0.5).astype(int)
    u = np.floor((X + Y) / vs + 0.5).astype(int)
    reg = g.a[s]
    reg[(k % 3 == 1) & (u % 3 != 0)] = P.idx('window', sh)
    top = GROUND + h
    g.box(cx - w / 2 + vs, cx + w / 2 - vs, cy - d / 2 + vs, cy + d / 2 - vs, top - vs, top, random.choice(['roof_green', 'roof_green', 'roof_grey']), sh)
    g.box(cx - w / 2, cx + w / 2, cy - d / 2, cy + d / 2, top - vs, top + 0, None) if False else None
    tx, ty = cx + random.choice([-1, 1]) * w * 0.2, cy + random.choice([-1, 1]) * d * 0.2
    g.box(tx - 1, tx + 1, ty - 1, ty + 1, top, top + 2, random.choice(['tank_yellow', 'tank_yellow', 'tank_blue']), False)   # 옥상 물탱크
    g.box(cx - w / 2 + vs, cx - w / 2 + 3 * vs, cy + d / 2 - 3 * vs, cy + d / 2 - vs, top, top + 3, mat, sh)                     # 옥탑방
    emit(g)


# 주변 풍경(도시, 강, 산)을 만들지 여부. 지금은 옥상 건물만 둔다.
SCENERY = False


def build_tower():
    # 우리 건물 몸통 (옥상 아래)
    gt = Grid(P, (-21, -21, GROUND), (21, 21, -0.6), 1.0)
    s = gt.box(-20.5, 20.5, -20.5, 20.5, GROUND, -0.6, 'glass_navy', 1)
    X, Y, Z = gt.coords(s)
    k = np.floor(-Z).astype(int)
    u = np.floor(X + Y + 100).astype(int)
    reg = gt.a[s]
    reg[k % 4 == 0] = P.idx('spandrel', 1)
    reg[(u % 3 == 0) & (k % 4 != 0)] = P.idx('glass_navy', 2)
    reg[Z > -2.2] = P.idx('concrete', 1)
    emit(gt)


def build_city():
    if not SCENERY:
        build_tower()
        return
    BLK, ROAD = 96.0, 16.0
    NB = 5
    ext = BLK * (NB + 0.5)
    # --- 지면 (2m 복셀): 인도, 도로, 횡단보도, 강, 공원
    vs = 2.0
    g = Grid(P, (-ext, -ext, GROUND - 2), (ext, ext + 320, GROUND + 6), vs)
    s = g.box(-ext, ext, -ext, ext + 320, GROUND - 2, GROUND, 'lot', True)
    X, Y, _ = g.coords(s)
    reg = g.a[s]
    rx = np.abs(((X + BLK / 2) % BLK) - BLK / 2)        # 가장 가까운 도로 중심선까지 거리
    ry = np.abs(((Y + BLK / 2) % BLK) - BLK / 2)
    side = (rx < ROAD / 2 + 4) | (ry < ROAD / 2 + 4)
    road = (rx < ROAD / 2) | (ry < ROAD / 2)
    reg[side] = P.idx('sidewalk')
    reg[road] = (P.names['asphalt'][0] + rng.integers(0, 2, reg.shape)).astype(np.uint8)[road]
    cross_x = (rx < ROAD / 2) & (ry > ROAD / 2 + 1) & (ry < ROAD / 2 + 7) & ((np.floor(X / vs) % 2) == 0)
    cross_y = (ry < ROAD / 2) & (rx > ROAD / 2 + 1) & (rx < ROAD / 2 + 7) & ((np.floor(Y / vs) % 2) == 0)
    reg[cross_x | cross_y] = P.idx('lane')
    RIV0 = BLK * 2.5 + 30
    park = (Y > RIV0 - 40) & (Y < RIV0)
    reg[park] = (P.names['park'][0] + rng.integers(0, 3, reg.shape)).astype(np.uint8)[park]
    reg[(Y > RIV0 - 22) & (Y < RIV0 - 16)] = P.idx('sidewalk')      # 강변 자전거길
    river = (Y >= RIV0) & (Y < RIV0 + 190)
    reg[river] = (P.names['river'][0] + ((np.floor(X / 6) + np.floor(Y / 2) * 3) % 3)).astype(np.uint8)[river]
    far = Y >= RIV0 + 190
    reg[far] = P.idx('lot')
    top = 1      # 지면 위 첫 칸
    # 가로수 (은행나무가 섞인다), 자동차
    Xi, Yi = X[:, :, 0], Y[:, :, 0]
    rxi, ryi = rx[:, :, 0], ry[:, :, 0]
    tree = ((np.abs(rxi - (ROAD / 2 + 3)) < 1.1) & ((np.floor(Yi / vs) % 5) == 0) & (ryi > ROAD)) | ((np.abs(ryi - (ROAD / 2 + 3)) < 1.1) & ((np.floor(Xi / vs) % 5) == 0) & (rxi > ROAD))
    tree &= (Yi < RIV0 - 40)
    tree |= (Yi > RIV0 - 38) & (Yi < RIV0 - 24) & (rng.random(Xi.shape) < 0.06)
    tcol = np.where(rng.random(Xi.shape) < 0.18, P.idx('ginkgo'), P.names['tree'][0] + rng.integers(0, 3, Xi.shape)).astype(np.uint8)
    for dz in (1, 2):
        lay = g.a[:, :, top + dz]
        lay[tree] = tcol[tree]
    g.a[:, :, top][tree] = P.idx('trunk')
    lanes = (np.abs(rxi - 2) < 1.1) | (np.abs(rxi - 6) < 1.1) | (np.abs(ryi - 2) < 1.1) | (np.abs(ryi - 6) < 1.1)
    car = lanes & (rng.random(Xi.shape) < 0.07) & (Yi < RIV0 - 40) & ~(cross_x | cross_y)[:, :, 0]
    ccols = np.array([P.idx(n) for n in ['car_white', 'car_white', 'car_silver', 'car_black', 'car_black', 'taxi', 'bus_blue', 'bus_green']], np.uint8)
    g.a[:, :, top][car] = ccols[rng.integers(0, len(ccols), Xi.shape)][car]
    # 다리 (강을 건너는 도로)
    for bx in (-BLK, BLK * 2):
        g.box(bx - 9, bx + 9, RIV0 - 20, RIV0 + 200, GROUND + 4, GROUND + 6, 'concrete', False)
        g.box(bx - 7, bx + 7, RIV0 - 20, RIV0 + 200, GROUND + 6, GROUND + 6.1, 'asphalt', False) if False else None
        for py in np.arange(RIV0 + 10, RIV0 + 190, 36):
            g.box(bx - 4, bx + 4, py, py + 4, GROUND - 2, GROUND + 4, 'concrete_dark', False)
    emit(g)

    build_tower()

    # --- 블록별 건물
    num = 101
    for bi in range(-NB, NB + 1):
        for bj in range(-NB, NB + 1):
            if bi == 0 and bj == 0:
                continue
            cx, cy = bi * BLK, bj * BLK
            if cy + 40 > RIV0 - 44:
                if cy < RIV0 + 190:
                    continue
            dist = math.hypot(cx, cy)
            vs = 1.0 if dist < 150 else (2.0 if dist < 330 else 4.0)
            inner = BLK - ROAD - 10     # 건물이 들어갈 수 있는 폭
            beyond = cy > RIV0
            if beyond or bi <= -2:          # 강 건너 / 서쪽: 아파트 단지
                for row in (-1, 1):
                    h = random.choice([62, 74, 86, 98, 104]) if not beyond else random.choice([70, 90, 110])
                    w = inner - random.choice([0, 8, 16])
                    apartment(cx + random.choice([-4, 0, 4]), cy + row * 20, w - (w % vs), 14 - (14 % vs) if vs < 4 else 16, h - (h % vs), vs, num, random.choice(['accent_brown', 'accent_blue', 'accent_green']))
                    num = num + 1 if num % 10 < 7 and str(num + 1).strip('0123579') == '' else {101: 102, 102: 103, 103: 105, 105: 107, 107: 201, 201: 202, 202: 203, 203: 205, 205: 207, 207: 301, 301: 302, 302: 303, 303: 305, 305: 307, 307: 101}.get(num, 101)
            elif bj <= -2 and abs(bi) <= 3:  # 북쪽: 저층 주택가
                n = 4
                lot = inner / n
                for i in range(n):
                    for j in range(n):
                        if random.random() < 0.08:
                            continue
                        w, d = lot - random.choice([3, 4, 5]), lot - random.choice([3, 4, 5])
                        villa(round(cx - inner / 2 + lot * (i + 0.5)), round(cy - inner / 2 + lot * (j + 0.5)), int(w), int(d), random.choice([9, 12, 12, 15, 18]), 1.0 if vs == 1 else 2.0)
            else:                            # 도심: 유리 타워와 오피스
                n = 2
                lot = inner / n
                for i in range(n):
                    for j in range(n):
                        w = lot - random.choice([4, 6, 8, 10])
                        d = lot - random.choice([4, 6, 8, 10])
                        w, d = w - (w % (vs * 2)), d - (d % (vs * 2))
                        east = bi >= 1
                        base = random.choice([56, 72, 96, 128]) if not east else random.choice([96, 136, 168, 200, 240])
                        if dist < 110:
                            base = random.choice([96, 120, 136, 152, 176, 208])
                        h = base - (base % (vs * 4))
                        px, py = cx - inner / 2 + lot * (i + 0.5), cy - inner / 2 + lot * (j + 0.5)
                        px, py = px - (px % vs), py - (py % vs)
                        if random.random() < (0.65 if east else 0.4):
                            tower_glass(px, py, w, d, h, vs, random.choice(['glass', 'glass_teal', 'glass_navy']))
                        else:
                            tower_office(px, py, w, d, h, vs)
    # 초고층 한 동 (멀리)
    for k2 in range(8):
        w = 44 - k2 * 4
        g2 = Grid(P, (300 - w / 2, -200 - w / 2, GROUND + k2 * 44), (300 + w / 2, -200 + w / 2, GROUND + (k2 + 1) * 44), 4.0)
        s = g2.box(300 - w / 2, 300 + w / 2, -200 - w / 2, -200 + w / 2, GROUND + k2 * 44, GROUND + (k2 + 1) * 44, 'glass', 1)
        Z = g2.coords(s)[2]
        g2.a[s][(np.floor(Z / 4) % 3) == 0] = P.idx('spandrel', 1)
        emit(g2)


def build_mountains():
    # 북쪽 산줄기 (16m 복셀 높이장). 능선 하나에 송신탑.
    vs = 16.0
    g = Grid(P, (-1500, -1700, GROUND - 16), (1500, -480, GROUND + 520), vs)
    nx, ny, nz = g.a.shape
    xs = g.lo[0] + (np.arange(nx) + 0.5) * vs
    ys = g.lo[1] + (np.arange(ny) + 0.5) * vs
    X, Y = np.meshgrid(xs, ys, indexing='ij')
    hgt = np.zeros_like(X)
    for (px, py, ph, pr) in [(-700, -1100, 420, 420), (-200, -1250, 500, 380), (350, -1150, 380, 400), (900, -1000, 300, 380), (-1200, -900, 260, 360), (80, -800, 170, 240), (620, -820, 200, 230), (-520, -780, 150, 260), (1300, -1300, 360, 420)]:
        hgt = np.maximum(hgt, ph * np.exp(-(((X - px) / pr) ** 2 + ((Y - py) / pr) ** 2)))
    hgt += 14 * np.sin(X / 70) * np.cos(Y / 55) + 8 * np.sin(X / 23 + Y / 31)
    hgt *= np.clip((-480 - Y) / 220, 0, 1)
    hk = np.clip((hgt / vs).astype(int), 0, nz - 2)
    Z = np.arange(nz)[None, None, :]
    solid = Z <= hk[:, :, None]
    col = np.where(Z * vs > 330 + 30 * np.sin(X / 40)[:, :, None], P.names['rock'][0], np.where((Z + (X / 64).astype(int)[:, :, None]) % 5 < 2, P.names['mountain_dark'][0], P.names['mountain'][0]))
    col = (col + rng.integers(0, 3, col.shape)).astype(np.uint8)
    g.a[solid] = col[solid]
    g.a[:, :, 0] = np.where(hk > 0, g.a[:, :, 0], 0)
    emit(g)
    tx, ty = 620, -820
    gt = Grid(P, (tx - 8, ty - 8, GROUND + 180), (tx + 8, ty + 8, GROUND + 380), 4.0)
    gt.box(tx - 4, tx + 4, ty - 4, ty + 4, GROUND + 180, GROUND + 300, 'white', False)
    gt.box(tx - 8, tx + 8, ty - 8, ty + 8, GROUND + 300, GROUND + 316, 'stainless', False)
    gt.box(tx - 2, tx + 2, ty - 2, ty + 2, GROUND + 316, GROUND + 380, 'red', False)
    emit(gt)


# ------------------------------------------------------------------ 캐릭터 공통
def char_palette(name, cols, index):
    img = bpy.data.images.new(name, 16, 16, alpha=False)
    px = np.zeros((256, 4), np.float32); px[:, 3] = 1
    for nm, idx in index.items():
        px[idx, :3] = np.array(cols[nm]) / 255
    img.pixels.foreach_set(px.reshape(-1))
    save_png(img, os.path.join(VOX_DIR, name + '.png'))
    return img


def char_parts(prefix, parts, V, mat, col):
    """parts: 이름 → (복셀 배열, 회전축(복셀), 발밑 원점(복셀)). 회전축이 메시 원점이 되게 만든다."""
    manifest, objs = {}, {}
    for name, (a, piv, org) in parts.items():
        pv = np.array(piv, float) * V
        Pq, Cq = voxlib.quads(a, V, -pv)
        ob = make_obj(prefix + name, Pq, Cq, mat, col)
        rel = pv - np.array(org, float) * V
        ob.location = rel
        manifest[name] = {'pivot': [round(float(rel[0]), 4), round(float(rel[2]), 4), round(float(rel[1]), 4)]}   # Unity 좌표
        objs[name] = ob
    return objs, manifest


# ------------------------------------------------------------------ 비둘기 (1.25cm 복셀)
PIGEON_SCALE = 1.28
PIG = {'body': 1, 'belly': 2, 'wing': 3, 'bar': 4, 'tail': 5, 'neck_a': 6, 'neck_b': 7, 'head': 8, 'eye': 9, 'beak': 10, 'cere': 11, 'leg': 12,
       'tailband': 13, 'body2': 14, 'wing2': 15, 'pupil': 16, 'claw': 17}
PIG_VARIANTS = [  # 흔한 집비둘기 색 변이
    dict(body=(150, 158, 168), belly=(168, 174, 182), wing=(176, 182, 190), bar=(52, 56, 64), tail=(120, 128, 138), neck_a=(70, 140, 110), neck_b=(140, 90, 160), head=(96, 108, 124), tailband=(50, 54, 62)),
    dict(body=(96, 104, 116), belly=(110, 118, 128), wing=(84, 90, 100), bar=(40, 42, 48), tail=(80, 86, 96), neck_a=(60, 130, 100), neck_b=(120, 80, 150), head=(74, 82, 96), tailband=(36, 38, 44)),
    dict(body=(214, 214, 210), belly=(232, 232, 228), wing=(196, 198, 200), bar=(120, 124, 130), tail=(190, 192, 194), neck_a=(150, 190, 170), neck_b=(190, 160, 200), head=(220, 220, 216), tailband=(110, 114, 120)),
    dict(body=(168, 132, 112), belly=(190, 160, 142), wing=(196, 176, 160), bar=(128, 72, 52), tail=(170, 140, 122), neck_a=(150, 100, 90), neck_b=(170, 100, 130), head=(150, 108, 92), tailband=(120, 70, 52)),
    dict(body=(124, 132, 142), belly=(140, 148, 158), wing=(104, 110, 120), bar=(60, 64, 72), tail=(100, 108, 118), neck_a=(64, 136, 120), neck_b=(130, 92, 164), head=(84, 94, 110), tailband=(44, 48, 56)),
    dict(body=(160, 166, 174), belly=(226, 226, 222), wing=(226, 226, 222), bar=(70, 74, 82), tail=(130, 136, 146), neck_a=(74, 146, 116), neck_b=(146, 96, 166), head=(104, 114, 130), tailband=(54, 58, 66)),
]
PIG_FIXED = dict(eye=(236, 126, 28), beak=(58, 54, 52), cere=(238, 234, 228), leg=(210, 106, 100), pupil=(22, 22, 26), claw=(110, 70, 68))


def build_pigeon():
    V = 0.0125
    NX, NY, NZ = 42, 48, 36      # x: 중심 21, y: 꼬리 0 → 부리 47, z: 위
    c = 21.0

    def grid(nx=NX):
        Ii, Ji, Ki = np.meshgrid(np.arange(nx), np.arange(NY), np.arange(NZ), indexing='ij')
        return np.zeros((nx, NY, NZ), np.uint8), Ii, Ji, Ki, Ii + 0.5, Ji + 0.5, Ki + 0.5

    a, Ii, Ji, Ki, I, J, K = grid()
    ell = lambda ce, r: ((I - ce[0]) / r[0]) ** 2 + ((J - ce[1]) / r[1]) ** 2 + ((K - ce[2]) / r[2]) ** 2 <= 1
    org = (c, 22, 0)
    parts = {}
    # 몸통 + 꼬리
    body = ell((c, 21, 14), (6.8, 12.6, 6.5)) | ell((c, 28, 15.8), (6.2, 6.6, 6.3)) | ell((c, 13, 13.6), (5.4, 8, 4.8))
    a[body] = PIG['body']
    a[body & (((Ji // 2 + Ki // 2) % 3) == 0) & (K > 11)] = PIG['body2']      # 깃털 결
    a[body & (K <= 10.5)] = PIG['belly']
    tail = (J < 12) & (K >= 12) & (K < 15) & (np.abs(I - c) <= np.minimum(4.6, 2.2 + J / 2.6))
    a[tail] = PIG['tail']
    a[tail & ((Ii % 2) == 0) & (J >= 3.2) & (J < 10)] = PIG['body2']
    a[tail & (J < 3.2)] = PIG['tailband']
    parts['body'] = (a, (c, 22, 0), org)
    # 머리 + 목 (목 밑동이 회전축)
    a = np.zeros_like(a)
    neck = (((I - c) ** 2 + (J - 31 - (K - 18) * 0.28) ** 2) <= 14.5) & (K >= 17) & (K < 27)
    a[neck] = np.where((((Ii + Ki) // 2) + (Ji // 2)) % 2 == 0, PIG['neck_a'], PIG['neck_b'])[neck]
    parts['neck'] = (a, (c, 31, 18), org)      # 목은 따로: 굶주리면 길게 늘어난다
    a = np.zeros_like(a)
    a[ell((c, 34.6, 29.4), (4.6, 5.3, 4.5))] = PIG['head']
    a[(J >= 39.2) & (J < 44) & (K >= 27) & (K < 29.6) & (np.abs(I - c) <= np.where(J < 42, 1.6, 0.9))] = PIG['beak']
    a[(J >= 38.6) & (J < 41) & (K >= 29.6) & (K < 31) & (np.abs(I - c) <= 1.6)] = PIG['cere']
    for xi in (16, 25):
        a[xi, 35:37, 29:31] = PIG['eye']
        a[xi, 36, 30] = PIG['pupil']
    parts['head'] = (a, (c, 33.2, 26), org)
    # 접은 날개 (좌우): 두 겹, 검은 띠 두 줄, 깃 무늬
    w1 = (((J - 19) / 11.4) ** 2 + ((K - 15.4) / 5.6) ** 2 <= 1) | ((J >= 3) & (J < 11) & (K >= 12.5) & (K <= 17 - (11 - J) / 2.2))
    w2 = ((J - 19.5) / 9.6) ** 2 + ((K - 15.6) / 4.2) ** 2 <= 1
    band = J - (K - 12) / 2
    bars = ((band >= 9.5) & (band < 11.5)) | ((band >= 15.5) & (band < 17.5)) | (J < 6.5)
    for name, inner, outer, sx in (('wingL', 28, 29, 1), ('wingR', 13, 12, -1)):
        a = np.zeros_like(a)
        for xi, m in ((inner, w1), (outer, w2)):
            lay = a[xi]
            lay[m[xi]] = PIG['wing']
            lay[(m & ((Ji + Ki) % 4 == 0) & (J > 18))[xi]] = PIG['wing2']
            lay[(m & bars)[xi]] = PIG['bar']
        parts[name] = (a, (c + sx * 7.5, 26, 19), org)
    # 펼친 날개 (푸드덕/덮치기/날아갈 때/굶주렸을 때)
    for name, sx in (('wingL_open', 1), ('wingR_open', -1)):
        a2, Ii2, Ji2, Ki2, _, _, _ = grid(70)
        for i in range(1, 23):
            xi = 35 + sx * (6 + i) - (1 if sx < 0 else 0)
            j0, j1 = int(14 + i * 0.45), int(31 - i * 0.3)
            a2[xi, j0:j1 + 1, 18:20] = PIG['wing']
            a2[xi, j0 + 5, 18:20] = PIG['bar'] if i > 3 else PIG['wing']
            a2[xi, j0:j0 + 2, 18:20] = PIG['bar']
            if i % 3 == 0:
                a2[xi, j0, 18:20] = 0
            if i >= 19:
                a2[xi, j0:j1 + 1, 18:20] = PIG['bar']
            if i % 2 == 0:
                a2[xi, j1 - 2:j1, 19] = PIG['wing2']
        parts[name] = (a2, (35 + sx * 7, 24, 19), (35, 22, 0))
    # 다리와 발가락
    for name, xs, sx in (('legL', (23, 24), 1), ('legR', (17, 18), -1)):
        a = np.zeros_like(a)
        for xi in xs:
            a[xi, 20:22, 0:10] = PIG['leg']
            a[xi, 22:26, 0] = PIG['leg']
            a[xi, 18:20, 0] = PIG['leg']
            a[xi, 25, 0] = PIG['claw']
        for xi in (xs[0] - 1, xs[1] + 1):
            a[xi, 22:25, 0] = PIG['leg']
            a[xi, 24, 0] = PIG['claw']
        parts[name] = (a, (xs[0] + 1, 21, 9.5), org)
    mats = []
    for vi, var in enumerate(PIG_VARIANTS):
        cols = dict(var, **PIG_FIXED)
        cols['body2'] = tuple(int(v * 0.9) for v in var['body'])
        cols['wing2'] = tuple(int(v * 0.9) for v in var['wing'])
        mats.append(palette_material(f'Pigeon{vi}', char_palette(f'pigeon_pal_{vi}', cols, PIG)))
    col = bpy.data.collections.new('PigeonParts')
    scene.collection.children.link(col)
    objs, manifest = char_parts('pigeon_', parts, V, mats[0], col)
    manifest['_scale'] = PIGEON_SCALE
    return objs, manifest, mats, col


# ------------------------------------------------------------------ 건물 경비 (2cm 복셀)
GRD = {'navy': 1, 'navy2': 2, 'trouser': 3, 'skin': 4, 'skin2': 5, 'hair': 6, 'white': 7, 'yellow': 8, 'gun': 9, 'gun2': 10, 'wood': 11, 'belt': 12, 'shoe': 13, 'eye': 14, 'silver': 15,
       'vest': 16, 'vest2': 17, 'reflect': 18, 'trouser2': 19, 'sole': 20, 'lip': 21, 'wood2': 22, 'navy3': 23, 'red': 24}
GRD_COLS = dict(navy=(38, 52, 92), navy2=(32, 44, 80), navy3=(48, 64, 108), trouser=(36, 40, 56), trouser2=(28, 32, 46), skin=(234, 192, 158), skin2=(210, 158, 128), hair=(30, 27, 28),
                white=(240, 240, 234), yellow=(240, 196, 48), gun=(50, 52, 58), gun2=(88, 92, 100), wood=(134, 90, 56), wood2=(108, 70, 42), belt=(22, 22, 26), shoe=(28, 28, 32), sole=(60, 58, 56),
                eye=(28, 28, 34), silver=(198, 202, 208), vest=(206, 232, 44), vest2=(180, 208, 36), reflect=(222, 226, 230), lip=(186, 112, 104), red=(200, 50, 44))


def build_guard():
    V = 0.02
    NX, NY, NZ = 48, 80, 96      # x 중심 24(+x 가 오른손), y 앞쪽이 +, z 위. 키 약 1.86m
    Ii, Ji, Ki = np.meshgrid(np.arange(NX), np.arange(NY), np.arange(NZ), indexing='ij')
    I, J, K = Ii + 0.5, Ji + 0.5, Ki + 0.5
    A = lambda: np.zeros((NX, NY, NZ), np.uint8)
    C = GRD
    org = (24, 24, 0)
    parts = {}
    sup = lambda cx, cy, rx, ry, p=3.0: (np.abs((I - cx) / rx) ** p + np.abs((J - cy) / ry) ** p) <= 1
    ell = lambda c, r: ((I - c[0]) / r[0]) ** 2 + ((J - c[1]) / r[1]) ** 2 + ((K - c[2]) / r[2]) ** 2 <= 1
    zr = lambda z0, z1: (K >= z0) & (K < z1)
    noise = rng.random((NX, NY, NZ))

    def capsule(p0, p1, r0, r1):
        p0 = np.array(p0, float); p1 = np.array(p1, float)
        d = p1 - p0; L2 = float(d @ d)
        t = np.clip(((I - p0[0]) * d[0] + (J - p0[1]) * d[1] + (K - p0[2]) * d[2]) / L2, 0, 1)
        dist2 = (I - p0[0] - t * d[0]) ** 2 + (J - p0[1] - t * d[1]) ** 2 + (K - p0[2] - t * d[2]) ** 2
        return dist2 <= (r0 + (r1 - r0) * t) ** 2, t

    def paint_front(a, xs, zs, col, back=False):
        for x in xs:
            for z in zs:
                ys = np.nonzero(a[x, :, z])[0]
                if len(ys):
                    a[x, ys[0] if back else ys[-1], z] = col

    # ---- 몸통 + 머리 + 모자
    a = A()
    zt = np.clip((K - 46) / 26, 0, 1)                         # 허리 0 → 어깨 1
    torso = zr(46, 73) & (np.abs((I - 24) / (9.6 + 3.2 * zt)) ** 3 + np.abs((J - 24) / (6.2 + 1.0 * np.sin(zt * np.pi))) ** 3 <= 1)
    a[torso] = C['navy']
    a[torso & (noise < 0.14)] = C['navy2']
    a[torso & (noise > 0.93)] = C['navy3']
    a[ell((12.5, 24, 69.5), (4.6, 5.4, 4.4)) | ell((35.5, 24, 69.5), (4.6, 5.4, 4.4))] = C['navy']      # 어깨
    # 형광 안전조끼 + 반사띠
    shell = torso & ~(zr(46, 73) & (np.abs((I - 24) / (8.4 + 3.2 * zt)) ** 3 + np.abs((J - 24) / (5.0 + 1.0 * np.sin(zt * np.pi))) ** 3 <= 1))
    vest = shell & zr(50, 71) & (np.abs(I - 24) < 10.5)
    a[vest] = C['vest']
    a[vest & (noise < 0.2)] = C['vest2']
    a[vest & zr(55, 58)] = C['reflect']
    a[vest & (np.abs(np.abs(I - 24) - 6) < 1.2) & (K >= 58)] = C['reflect']
    a[shell & (np.abs(I - 24) < 0.6) & (J > 24) & zr(50, 68)] = C['belt']                   # 조끼 지퍼
    vneck = shell & (J > 24) & (K >= 66) & (np.abs(I - 24) < (K - 65) * 0.8)                  # V 넥: 셔츠와 넥타이
    a[vneck] = C['white']
    a[vneck & (np.abs(I - 24) < 1.1)] = C['belt']
    a[torso & zr(46, 49)] = C['belt']
    paint_front(a, range(22, 26), range(46, 49), C['silver'])
    a[32:36, 29:33, 46:52] = C['belt']                                                       # 허리 파우치
    a[33:35, 32, 49] = C['silver']
    paint_front(a, range(28, 33), range(62, 64), C['white'])                                 # 명찰
    paint_front(a, range(15, 20), range(61, 65), C['yellow'])                                # 가슴 배지
    paint_front(a, range(16, 19), range(62, 64), C['navy'])
    paint_front(a, range(17, 31), range(60, 65), C['navy'], back=True)                       # 등판 'SECURITY' 표지
    paint_front(a, range(18, 30), range(61, 64), C['reflect'], back=True)
    for x in (19, 22, 25, 28):
        paint_front(a, (x,), range(61, 64), C['navy'], back=True)
    a[13:17, 29:32, 62:69] = C['belt']                                                       # 무전기
    a[14:16, 31, 64:67] = C['gun2']
    a[13, 30, 69:75] = C['belt']
    a[14, 31, 67] = C['red']
    for sx in (10, 35):                                                                      # 견장
        a[sx:sx + 3, 21:27, 73] = C['yellow']
    # 목, 머리
    a[zr(72, 76) & ((I - 24) ** 2 + (J - 24) ** 2 <= 14)] = C['skin2']
    head = ell((24, 24.6, 82.5), (7.0, 7.6, 8.2))
    a[head] = C['skin']
    a[ell((16.8, 24, 82), (1.3, 1.8, 2.4)) | ell((31.2, 24, 82), (1.3, 1.8, 2.4))] = C['skin2']   # 귀
    hair = head & ((J < 21.5 + (K - 78) * 0.25) | (K > 87.5)) & (K > 77)
    a[hair] = C['hair']
    a[head & (np.abs(I - 24) > 5.6) & (K > 82) & (J < 27)] = C['hair']                       # 옆머리
    for x0 in (19, 26):
        paint_front(a, (x0, x0 + 1, x0 + 2), (83, 84), C['white'])
        paint_front(a, (x0 + 1,), (83, 84), C['eye'])
        paint_front(a, (x0, x0 + 1, x0 + 2), (86,), C['hair'])                               # 눈썹
    a[23:25, 32:34, 79:83] = C['skin2']                                                      # 코
    a[head & (J > 24) & zr(79, 83) & (np.abs(I - 24) < 1.0)] = C['skin2']
    paint_front(a, range(22, 26), (77,), C['lip'])
    # 정모
    crown = zr(87, 93) & sup(24, 24, 8.2 + (K - 87) * 0.25, 8.6 + (K - 87) * 0.25, 2.6)
    a[crown] = C['navy']
    a[crown & (noise < 0.12)] = C['navy2']
    a[zr(92, 93) & sup(24, 24, 9.0, 9.4, 2.6)] = C['navy2']
    a[zr(86, 88) & sup(24, 24, 8.3, 8.7, 2.6)] = C['belt']                                   # 모자 띠
    a[zr(86, 87) & (((I - 24) / 8.4) ** 2 + ((J - 30) / 7.5) ** 2 <= 1) & (J > 30)] = C['belt']   # 챙
    a[zr(87, 88) & (((I - 24) / 7.6) ** 2 + ((J - 30) / 5.5) ** 2 <= 1) & (J > 31)] = C['belt']
    paint_front(a, range(22, 26), range(88, 92), C['yellow'])                                # 모표
    paint_front(a, (23, 24), (89, 90), C['silver'])
    paint_front(a, range(17, 31), (87,), C['yellow'])                                        # 금색 줄
    parts['body'] = (a, (24, 24, 0), org)

    # ---- 다리
    for name, cx, sx in (('legR', 29.6, 1), ('legL', 18.4, -1)):
        a = A()
        zl = np.clip((K - 5) / 41, 0, 1)
        leg = zr(5, 47) & (np.abs((I - cx) / (3.9 + 1.3 * zl)) ** 3 + np.abs((J - 24) / (4.4 + 1.5 * zl)) ** 3 <= 1)
        a[leg] = C['trouser']
        a[leg & (noise < 0.13)] = C['trouser2']
        a[leg & (np.abs(I - cx - sx * 4.4) < 0.9) & (np.abs(J - 24) < 1.0)] = C['navy3']     # 옆줄
        a[leg & zr(5, 7)] = C['trouser2']
        shoe = zr(0, 6) & (np.abs((I - cx) / 4.6) ** 3 + np.abs((J - 27) / 9.5) ** 3 <= 1) & (K < 6.5 - np.clip(J - 30, 0, 9) * 0.35)
        a[shoe] = C['shoe']
        a[shoe & zr(0, 1)] = C['sole']
        a[shoe & zr(4, 5) & (J > 27) & (J < 31) & (np.abs(I - cx) < 2)] = C['gun2']          # 끈
        parts[name] = (a, (cx, 24, 46), org)

    # ---- 조준 자세의 팔 + 소총 (어깨 높이가 회전축)
    a = A()
    RX = 30                                                                                  # 총은 오른쪽 가슴 앞
    def arm(sh, el, hand):
        m, _ = capsule(sh, el, 3.9, 3.3); a[m] = C['navy']
        a[m & (noise < 0.14)] = C['navy2']
        m, t = capsule(el, hand, 3.3, 2.6); a[m] = C['navy']
        a[m & (noise < 0.14)] = C['navy2']
        a[m & (t > 0.74) & (t <= 0.8)] = C['reflect']                                        # 소매 끝
        a[m & (t > 0.8)] = C['skin']
        a[ell(hand, (2.9, 3.1, 2.9))] = C['skin']
    arm((36.5, 25, 69), (39.5, 31, 58.5), (RX + 1.5, 41.5, 61.5))                             # 오른팔: 손잡이
    arm((11.5, 25, 69), (15, 39, 58.5), (RX - 1, 55, 63.5))                                   # 왼팔: 총열 덮개
    g = lambda y0, y1, z0, z1, col, w=1: a.__setitem__((slice(RX - w, RX + w + 1), slice(y0, y1), slice(z0, z1)), C[col])
    g(29, 31, 62, 70, 'belt')                                                                # 개머리판 받침
    for y in range(31, 39):
        g(y, y + 1, 62 + (y - 31) // 3, 70, 'wood')
    g(31, 39, 68, 69, 'wood2')
    g(39, 53, 64, 70, 'gun')                                                                 # 몸통
    g(40, 52, 66, 68, 'gun2', 2)
    g(43, 48, 67, 68, 'belt', 2)                                                             # 탄피 배출구
    g(39, 53, 70, 71, 'gun2', 0)                                                             # 레일
    g(40, 43, 71, 73, 'gun', 0); g(42, 43, 73, 74, 'gun2', 0)                                 # 가늠자
    for z in range(57, 64):                                                                  # 권총 손잡이
        g(40 - (63 - z) // 3, 43 - (63 - z) // 3, z, z + 1, 'wood2')
    g(43, 46, 62, 64, 'gun2', 0)                                                             # 방아쇠울
    for z in range(54, 64):                                                                  # 탄창
        g(47 + (63 - z) // 4, 51 + (63 - z) // 4, z, z + 1, 'gun2')
    g(53, 64, 64, 69, 'wood')                                                                # 총열 덮개
    for y in range(54, 64, 2):
        g(y, y + 1, 66, 67, 'wood2', 2)
    g(64, 76, 66, 68, 'gun', 0)                                                              # 총열
    a[RX, 64:76, 65] = C['gun']; a[RX - 1:RX + 2, 64:66, 65:69] = C['gun2']
    g(72, 73, 68, 71, 'gun2', 0)                                                             # 가늠쇠
    g(76, 79, 65, 69, 'gun2')                                                                # 소염기
    parts['aim'] = (a, (24, 24, 69), org)
    mat = palette_material('Guard', char_palette('guard_pal', GRD_COLS, GRD))
    col = bpy.data.collections.new('GuardParts')
    scene.collection.children.link(col)
    objs, manifest = char_parts('guard_', parts, V, mat, col)
    return objs, manifest, col


# ------------------------------------------------------------------ 조립
print('[vox] roof'); roof_grid = build_roof()
rp, rc = grid_quads(roof_grid)
roof = make_obj('roof', rp, rc, MAT)
print('[vox] roof quads', len(rp))
del roof_grid
print('[vox] city'); build_city()
city = make_obj('city', np.concatenate(CITY_P), np.concatenate(CITY_C), MAT)
print('[vox] city quads', len(city.data.polygons))
CITY_P.clear(); CITY_C.clear()
world_obs = [roof, city]
if SCENERY:
    print('[vox] mountains'); build_mountains()
    mnt = make_obj('mountains', np.concatenate(CITY_P), np.concatenate(CITY_C), MAT)
    print('[vox] mountain quads', len(mnt.data.polygons))
    world_obs.append(mnt)
else:
    for f in ('mountains.bytes', 'mountains.bytes.meta'):
        if os.path.exists(os.path.join(VOX_DIR, f)):
            os.remove(os.path.join(VOX_DIR, f))
pig, pig_manifest, pig_mats, pig_col = build_pigeon()
guard, guard_manifest, guard_col = build_guard()

# 내보내기
for ob in world_obs:
    print('[vox] export', ob.name, export_mesh(ob, os.path.join(VOX_DIR, ob.name + '.bytes')))
for name, ob in pig.items():
    loc = ob.location.copy(); ob.location = (0, 0, 0)
    export_mesh(ob, os.path.join(VOX_DIR, 'pigeon_' + name + '.bytes'))
    ob.location = loc
mapdata = {'half': 20, 'wallH': 1.2, 'obstacles': OBST}
with open(os.path.join(VOX_DIR, 'pigeon.json'), 'w') as f:
    json.dump(pig_manifest, f, indent=1)
for name, ob in guard.items():
    loc = ob.location.copy(); ob.location = (0, 0, 0)
    export_mesh(ob, os.path.join(VOX_DIR, 'guard_' + name + '.bytes'))
    ob.location = loc
with open(os.path.join(VOX_DIR, 'guard.json'), 'w') as f:
    json.dump(guard_manifest, f, indent=1)
with open(os.path.join(VOX_DIR, 'map.json'), 'w') as f:
    json.dump(mapdata, f, indent=1)
with open(os.path.join(ROOT, 'public', 'map-data.js'), 'w') as f:
    f.write('// blender/build.py 가 생성한 파일. 직접 고치지 마세요.\nexport const MAP_DATA = ' + json.dumps(mapdata, indent=1) + ';\n')
print('[vox] obstacles', len(OBST))

# ------------------------------------------------------------------ 조명과 렌더
world = bpy.data.worlds.new('Sky'); scene.world = world; world.use_nodes = True
nt = world.node_tree
sky = nt.nodes.new('ShaderNodeTexSky')
sky.sky_type = 'NISHITA'; sky.sun_elevation = math.radians(32); sky.sun_rotation = math.radians(215); sky.air_density = 1.6; sky.dust_density = 2.0; sky.sun_disc = False
nt.links.new(sky.outputs[0], nt.nodes['Background'].inputs[0])
nt.nodes['Background'].inputs[1].default_value = 0.22
sun_d = bpy.data.lights.new('Sun', 'SUN'); sun_d.energy = 4.0; sun_d.angle = math.radians(2.5); sun_d.color = (1.0, 0.93, 0.82)
sun = bpy.data.objects.new('Sun', sun_d); scene.collection.objects.link(sun)
sun.rotation_euler = (math.radians(58), 0, math.radians(215 + 180 - 215 + 35))

# 렌더용 비둘기 떼 (게임에서는 Unity 가 부품을 조립한다)
flock = bpy.data.collections.new('FlockPreview'); scene.collection.children.link(flock)
spots = [(-3, 7), (-1.8, 8.3), (-4.2, 9.0), (-2.4, 10.2), (-0.6, 6.2), (-5.0, 7.4), (-3.4, 11.6), (-0.8, 11.0), (-5.6, 10.4), (1.2, 1.4), (4.8, 5.0), (8.6, 5.0), (6.9, 9.2), (-4, 13.5), (-6, 15), (14, 10), (15.5, 5), (-2, 15.2), (14.6, 14), (-10, 13), (16, -7.6), (-8, -4), (-4, -5), (7, 1.2)]
for i, (sx, sy) in enumerate(spots):
    root = bpy.data.objects.new(f'pigeon_{i}', None); flock.objects.link(root)
    root.location = (sx, sy, 0); root.rotation_euler = (0, 0, random.uniform(0, 6.28)); root.scale = (PIGEON_SCALE,) * 3
    for name, ob in pig.items():
        if 'open' in name:
            continue
        c = ob.copy(); c.data = ob.data.copy() if i % 6 else ob.data
        if i % 6:
            c.data.materials[0] = pig_mats[i % 6]
        c.parent = root; flock.objects.link(c)
        if name == 'head' and i % 3 == 0:
            c.rotation_euler = (math.radians(-65), 0, 0)   # 쪼는 중
pig_col.hide_render = True
guard_root = bpy.data.objects.new('guard_root', None); scene.collection.objects.link(guard_root)
guard_root.location = (-1.6, 9.2, 0); guard_root.rotation_euler = (0, 0, math.radians(200))
for ob in guard.values():
    ob.parent = guard_root

bpy.ops.wm.save_as_mainfile(filepath=os.path.join(ASSETS, 'world.blend'))

if RENDER:
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 40
    scene.cycles.use_denoising = True
    try:
        prefs = bpy.context.preferences.addons['cycles'].preferences
        prefs.compute_device_type = 'METAL'; prefs.get_devices()
        for d in prefs.devices: d.use = True
        scene.cycles.device = 'GPU'
    except Exception as e:
        print('[vox] GPU 사용 불가, CPU 로 렌더:', e)
    scene.render.resolution_x, scene.render.resolution_y = 1600, 900
    scene.view_settings.view_transform = 'AgX'
    scene.view_settings.look = 'AgX - Medium High Contrast'
    cam_d = bpy.data.cameras.new('Cam'); cam = bpy.data.objects.new('Cam', cam_d); scene.collection.objects.link(cam); scene.camera = cam
    cam_d.clip_end = 5000

    def shot(name, pos, target, lens):
        cam.location = pos; cam_d.lens = lens
        d = np.array(target, float) - np.array(pos, float)
        cam.rotation_euler = (math.atan2(math.hypot(d[0], d[1]), -d[2]), 0, math.atan2(d[0], -d[1]) + math.pi) if False else (math.pi / 2 + math.atan2(d[2], math.hypot(d[0], d[1])), 0, math.atan2(-d[0], d[1]))
        scene.render.filepath = os.path.join(ASSETS, name)
        bpy.ops.render.render(write_still=True)
        print('[vox] rendered', name)

    shot('preview_overview.png', (34, 44, 30), (0, 0, -4), 24)
    shot('preview_ground.png', (-5.5, 12.6, 0.75), (3, 2, 2.6), 20)
    shot('preview_pigeon.png', (-2.1, 6.0, 0.45), (-3.0, 7.0, 0.28), 55)
    shot('preview_guard.png', (-2.9, 6.3, 1.35), (-1.6, 9.2, 1.02), 40)
    shot('preview_guard_back.png', (0.6, 11.6, 1.7), (-1.9, 8.2, 1.1), 40)
print('[vox] done')
