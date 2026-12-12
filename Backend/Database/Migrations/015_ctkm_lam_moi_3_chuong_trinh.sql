-- Xóa toàn bộ chương trình khuyến mãi cũ (CTKM, KM_THEO_SP / DH / VOUCHER, LUOT_SU_DUNG_KHUYEN_MAI), gỡ liên kết ở DON_HANG và CHIEN_DICH_THONG_BAO (giữ số tiền đã giảm của đơn), rồi tạo 3 chương trình mới: Black Friday 2026 (đã dừng), Mùa đông cho giày, Chào năm mới cho vợt cầu lông.
SET SQL_SAFE_UPDATES = 0;
START TRANSACTION;

UPDATE DON_HANG SET ma_ctkm = NULL WHERE ma_ctkm IS NOT NULL;
UPDATE CHIEN_DICH_THONG_BAO SET ma_ctkm = NULL WHERE ma_ctkm IS NOT NULL;
DELETE FROM LUOT_SU_DUNG_KHUYEN_MAI;
DELETE FROM KM_THEO_SP;
DELETE FROM KM_THEO_DH;
DELETE FROM KM_THEO_VOUCHER;
DELETE FROM CTKM;
ALTER TABLE CTKM AUTO_INCREMENT = 1;

INSERT INTO CTKM (ten_ctkm, loai_khuyen_mai, ngay_bat_dau, ngay_ket_thuc, trang_thai) VALUES
 ('Black Friday 2026', 'theo_voucher', '2026-11-20 00:00:00', '2026-11-30 23:59:59', 'ngung');
SET @bf = LAST_INSERT_ID();
INSERT INTO CTKM (ten_ctkm, loai_khuyen_mai, ngay_bat_dau, ngay_ket_thuc, trang_thai) VALUES
 ('Ưu đãi mùa đông - Giày thể thao', 'theo_voucher', '2026-12-01 00:00:00', '2027-02-28 23:59:59', 'hoat_dong');
SET @md = LAST_INSERT_ID();
INSERT INTO CTKM (ten_ctkm, loai_khuyen_mai, ngay_bat_dau, ngay_ket_thuc, trang_thai) VALUES
 ('Chào năm mới 2027 - Vợt cầu lông', 'theo_voucher', '2026-12-26 00:00:00', '2027-01-31 23:59:59', 'hoat_dong');
SET @nm = LAST_INSERT_ID();

-- Black Friday: giảm 20% áo hoodie nỉ và áo khoác gió; hóa đơn từ 1 triệu giảm 5%, từ 2 triệu giảm 10%; mã BLACKFRIDAY26 giảm 15%.
INSERT INTO KM_THEO_SP (ma_ctkm, ma_san_pham, phan_tram_giam)
 SELECT @bf, ma_san_pham, 20.00 FROM SAN_PHAM WHERE ma_san_pham IN (20, 29);
INSERT INTO KM_THEO_DH (ma_ctkm, muc_tien_don_hang, phan_tram_giam) VALUES (@bf, 1000000, 5.00), (@bf, 2000000, 10.00);
INSERT INTO KM_THEO_VOUCHER (ma_ctkm, ma_voucher, phan_tram_giam) VALUES (@bf, 'BLACKFRIDAY26', 15.00);

-- Mùa đông: mọi sản phẩm loại Giày giảm 15%; hóa đơn từ 1 triệu giảm 3%, từ 3 triệu giảm 5%; mã MUADONG26 giảm 10%.
INSERT INTO KM_THEO_SP (ma_ctkm, ma_san_pham, phan_tram_giam)
 SELECT @md, s.ma_san_pham, 15.00 FROM SAN_PHAM s JOIN LOAI_SP l ON l.ma_loai = s.ma_loai WHERE l.ten_loai = 'Giày';
INSERT INTO KM_THEO_DH (ma_ctkm, muc_tien_don_hang, phan_tram_giam) VALUES (@md, 1000000, 3.00), (@md, 3000000, 5.00);
INSERT INTO KM_THEO_VOUCHER (ma_ctkm, ma_voucher, phan_tram_giam) VALUES (@md, 'MUADONG26', 10.00);

-- Chào năm mới: mọi sản phẩm loại Vợt cầu lông giảm 10%; hóa đơn từ 1,5 triệu giảm 3%, từ 3 triệu giảm 5%; mã NAMMOI2027 giảm 8%.
INSERT INTO KM_THEO_SP (ma_ctkm, ma_san_pham, phan_tram_giam)
 SELECT @nm, s.ma_san_pham, 10.00 FROM SAN_PHAM s JOIN LOAI_SP l ON l.ma_loai = s.ma_loai WHERE l.ten_loai = 'Vợt cầu lông';
INSERT INTO KM_THEO_DH (ma_ctkm, muc_tien_don_hang, phan_tram_giam) VALUES (@nm, 1500000, 3.00), (@nm, 3000000, 5.00);
INSERT INTO KM_THEO_VOUCHER (ma_ctkm, ma_voucher, phan_tram_giam) VALUES (@nm, 'NAMMOI2027', 8.00);

COMMIT;
