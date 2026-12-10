local part = string.rep('[0-9a-f]', 8)
local id = part .. string.rep('%-' .. part, 4)

function IncomingHttpRequestFilter(method, uri, ip, username, headers)
    if uri == '/hospital-envelopes/rotation' then
        return username == 'hospital-rotation' and method == 'POST'
    end
    if username == 'hospital-rotation' then
        return false
    end
    if username ~= 'hospital-api' then
        return true
    end
    if method == 'POST' then
        return uri == '/tools/find' or uri == '/instances' or
            string.match(uri, '^/hospital%-envelopes/instances/' .. id .. '/verify$') ~= nil
    end
    return method == 'GET' and (
        string.match(uri, '^/studies/' .. id .. '$') ~= nil or
        string.match(uri, '^/series/' .. id .. '$') ~= nil or
        string.match(uri, '^/instances/' .. id .. '/simplified%-tags$') ~= nil or
        string.match(uri, '^/hospital%-envelopes/instances/' .. id .. '$') ~= nil
    )
end
