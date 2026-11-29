#!/usr/bin/env bash
set -euo pipefail
export DEBIAN_FRONTEND=noninteractive

# Cài Orthanc, phần mở rộng DICOMweb và các gói dành cho máy ảo demo.
apt-get update -qq
apt-get install -y -qq orthanc orthanc-dicomweb nginx curl ca-certificates
systemctl stop orthanc
systemctl disable --now nginx

# Chỉ chọn đĩa dữ liệu 64 GiB gắn tại LUN 0 và chỉ định dạng khi đĩa trống.
mount_dir=/srv/orthanc-data
disk=
for candidate in /dev/disk/azure/data/by-lun/0 /dev/disk/azure/scsi1/lun0; do
    if [[ -b "$candidate" ]]; then disk=$(readlink -f "$candidate"); break; fi
done
[[ -n "$disk" && "$(blockdev --getsize64 "$disk")" == 68719476736 ]] ||
    { echo 'Expected a 64 GiB Azure data disk at LUN 0.' >&2; exit 1; }
install -d -m 0755 "$mount_dir"
fstype=$(blkid -s TYPE -o value "$disk" || true)
if [[ -z "$fstype" ]]; then
    signatures=$(wipefs --no-act --output TYPE --noheadings "$disk")
    [[ $(lsblk -nro TYPE "$disk" | wc -l) -eq 1 && -z "$signatures" ]] ||
        { echo 'LUN 0 is not blank. Refusing to format it.' >&2; exit 1; }
    mkfs.ext4 -q -L orthanc-demo "$disk"
elif [[ "$fstype" != ext4 ]]; then
    echo 'LUN 0 has an unexpected filesystem.' >&2; exit 1
fi
# Gắn đĩa theo UUID để thư mục lưu và chỉ mục giữ nguyên sau khi khởi động lại.
uuid=$(blkid -s UUID -o value "$disk")
if ! grep -qE "[[:space:]]$mount_dir[[:space:]]" /etc/fstab; then
    printf 'UUID=%s %s ext4 defaults,nofail 0 2\n' "$uuid" "$mount_dir" >> /etc/fstab
fi
mountpoint -q "$mount_dir" || mount "$mount_dir"
[[ "$(findmnt -n -o UUID --mountpoint "$mount_dir")" == "$uuid" ]]
install -d -o orthanc -g orthanc -m 0750 "$mount_dir/storage" "$mount_dir/index"

# Yêu cầu đĩa đã gắn và giới hạn kết nối Orthanc ở loopback bằng chính sách systemd.
# HttpBindAddresses bổ sung ràng buộc socket với các bản Orthanc hỗ trợ tùy chọn này.
plugin=$(dpkg -L orthanc-dicomweb | grep '/libOrthancDicomWeb\.so$' | head -1)
[[ -f "$plugin" ]]
binary=$(command -v Orthanc)
install -d -m 0755 /etc/systemd/system/orthanc.service.d
cat > /etc/orthanc/hospital-demo.conf.json <<EOF
{
  "Name": "Hospital Imaging Demo",
  "StorageDirectory": "$mount_dir/storage",
  "IndexDirectory": "$mount_dir/index",
  "Plugins": ["$plugin"],
  "HttpBindAddresses": ["127.0.0.1"],
  "RemoteAccessAllowed": false,
  "AuthenticationEnabled": false,
  "OrthancExplorerEnabled": false,
  "WebDavEnabled": false,
  "DicomServerEnabled": false,
  "OverwriteInstances": false,
  "DicomWeb": { "Enable": true, "Root": "/dicom-web/", "EnableWado": false }
}
EOF
cat > /etc/systemd/system/orthanc.service.d/hospital-demo.conf <<EOF
[Unit]
RequiresMountsFor=$mount_dir
ConditionPathIsMountPoint=$mount_dir

[Service]
ExecStart=
ExecStart=$binary /etc/orthanc/hospital-demo.conf.json
IPAddressDeny=any
IPAddressAllow=localhost
EOF
systemctl daemon-reload
systemctl enable --now orthanc
curl --fail --silent --show-error --retry 8 --retry-delay 2 --retry-all-errors \
    'http://127.0.0.1:8042/dicom-web/studies' >/dev/null
dpkg-query -W orthanc orthanc-dicomweb
findmnt -n -o TARGET,FSTYPE --mountpoint "$mount_dir"

# Cài máy khách Tailscale, chờ người quản trị duyệt kết nối trước khi mở proxy riêng.
if ! command -v tailscale >/dev/null; then
    curl -fsSL https://pkgs.tailscale.com/stable/ubuntu/noble.noarmor.gpg -o /usr/share/keyrings/tailscale-archive-keyring.gpg
    curl -fsSL https://pkgs.tailscale.com/stable/ubuntu/noble.tailscale-keyring.list -o /etc/apt/sources.list.d/tailscale.list
    apt-get update -qq
    apt-get install -y -qq tailscale
fi
systemctl enable --now tailscaled
